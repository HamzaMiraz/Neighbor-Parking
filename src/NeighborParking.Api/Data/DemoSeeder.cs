using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Data;

/// <summary>
/// Deterministic development data: one community with an owner, an admin, two members (one parked),
/// a pending applicant, and a second community to show multi-community dashboards.
/// DEVELOPMENT ONLY — never enabled automatically in production.
/// </summary>
public sealed class DemoSeeder(AppDbContext db, PasswordHasher hasher, ILogger<DemoSeeder> logger)
{
    public const string DemoPassword = "DemoPass123!";

    public static readonly (string Email, string Name, string Phone, string Vehicle, string Plate)[] DemoUsers =
    [
        ("owner@demo.local", "Amina Rahman", "+8801700000001", "Toyota Corolla", "DHAKA-12-3456"),
        ("admin@demo.local", "Farhan Ahmed", "+8801700000002", "Honda Civic", "DHAKA-22-4821"),
        ("member@demo.local", "Nusrat Jahan", "+8801700000003", "Toyota Axio", "DHAKA-15-7364"),
        ("member2@demo.local", "Tanvir Hossain", "+8801700000005", "Suzuki Swift", "DHAKA-18-2290"),
        ("pending@demo.local", "Rafi Islam", "+8801700000004", "Nissan X-Trail", "DHAKA-31-1092"),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == "owner@demo.local", ct))
        {
            logger.LogInformation("Demo data already present; skipping seed.");
            return;
        }

        var hash = hasher.Hash(DemoPassword);
        var users = DemoUsers.Select(d => new User
        {
            Id = Guid.CreateVersion7(), FullName = d.Name, Email = d.Email, NormalizedEmail = d.Email,
            PasswordHash = hash, Phone = d.Phone, VehicleName = d.Vehicle, LicensePlate = d.Plate,
        }).ToList();
        db.Users.AddRange(users);
        var (owner, admin, member, member2, pending) = (users[0], users[1], users[2], users[3], users[4]);

        var lakeview = NewCommunity("Lakeview Residency", "LAKE2026", owner.Id, 7, 9,
            "A peaceful shared parking court for Lakeview residents.", "Road 12, Dhanmondi, Dhaka");
        var tower = NewCommunity("Gulshan Tower Offices", "GULSHAN7", admin.Id, 5, 8,
            "Basement parking for tower tenants.", "Gulshan Avenue, Dhaka");
        db.Communities.AddRange(lakeview, tower);

        var now = DateTime.UtcNow;
        Membership M(Community c, User u, MembershipRole role, MembershipStatus status) => new()
        {
            Id = Guid.CreateVersion7(), CommunityId = c.Id, UserId = u.Id, Role = role, Status = status,
            RequestedAt = now.AddDays(-10), DecidedAt = status == MembershipStatus.Pending ? null : now.AddDays(-9),
            DecidedByUserId = status == MembershipStatus.Pending ? null : c.OwnerUserId,
        };
        db.Memberships.AddRange(
            M(lakeview, owner, MembershipRole.Owner, MembershipStatus.Approved),
            M(lakeview, admin, MembershipRole.Admin, MembershipStatus.Approved),
            M(lakeview, member, MembershipRole.Member, MembershipStatus.Approved),
            M(lakeview, member2, MembershipRole.Member, MembershipStatus.Approved),
            M(lakeview, pending, MembershipRole.Member, MembershipStatus.Pending),
            M(tower, admin, MembershipRole.Owner, MembershipStatus.Approved),
            M(tower, owner, MembershipRole.Admin, MembershipStatus.Approved),
            M(tower, member, MembershipRole.Member, MembershipStatus.Approved));

        var lakeSlots = BuildLayout(lakeview, LakeviewLayout());
        var towerSlots = BuildLayout(tower, TowerLayout());
        db.ParkingSlots.AddRange(lakeSlots);
        db.ParkingSlots.AddRange(towerSlots);
        await db.SaveChangesAsync(ct);

        // Two active occupancies so the map shows both states.
        Park(lakeview, lakeSlots.Single(s => s.Name == "A-02"), member, member.Id, CheckInType.Self, now.AddMinutes(-95));
        Park(lakeview, lakeSlots.Single(s => s.Name == "B-05"), member2, admin.Id, CheckInType.AdminForce, now.AddMinutes(-20));
        Park(tower, towerSlots.Single(s => s.Name == "P1-03"), owner, owner.Id, CheckInType.Self, now.AddMinutes(-240));
        await db.SaveChangesAsync(ct);

        foreach (var c in new[] { lakeview, tower })
        {
            db.AuditLogs.Add(new AuditLog { Id = Guid.CreateVersion7(), CommunityId = c.Id, ActorUserId = c.OwnerUserId, Action = AuditActions.CommunityCreated, CreatedAt = now.AddDays(-10) });
            db.AuditLogs.Add(new AuditLog { Id = Guid.CreateVersion7(), CommunityId = c.Id, ActorUserId = c.OwnerUserId, Action = AuditActions.LayoutUpdated, CreatedAt = now.AddDays(-10).AddMinutes(5) });
        }
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Demo data created. Sign in with owner@demo.local / {Password}", DemoPassword);
    }

    private void Park(Community community, ParkingSlot slot, User user, Guid actorId, CheckInType type, DateTime at)
    {
        var occupancy = new Occupancy
        {
            Id = Guid.CreateVersion7(), CommunityId = community.Id, ParkingSlotId = slot.Id, UserId = user.Id,
            SlotNameSnapshot = slot.Name, VehicleNameSnapshot = user.VehicleName, LicensePlateSnapshot = user.LicensePlate,
            CheckInType = type, CheckedInAt = at, CheckedInByUserId = actorId,
        };
        db.Occupancies.Add(occupancy);
        slot.Status = SlotStatus.Occupied;
        slot.OccupiedByUserId = user.Id;
        slot.ActiveOccupancyId = occupancy.Id;
        community.MapVersion++;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.CreateVersion7(), CommunityId = community.Id, ActorUserId = actorId,
            Action = type == CheckInType.Self ? AuditActions.CheckIn : AuditActions.ForceCheckIn,
            TargetUserId = user.Id, TargetSlotId = slot.Id, TargetOccupancyId = occupancy.Id, CreatedAt = at,
        });
    }

    private static Community NewCommunity(string name, string code, Guid ownerId, int rows, int cols, string description, string address) => new()
    {
        Id = Guid.CreateVersion7(), Name = name, Code = code, OwnerUserId = ownerId, GridRows = rows, GridCols = cols,
        Description = description, Address = address, LayoutVersion = 2,
    };

    private static List<ParkingSlot> BuildLayout(Community community, List<StaticCell> cells)
    {
        community.LayoutJson = JsonSerializer.Serialize(cells.Where(c => c.Type != CellType.Parking).ToList(), JsonDefaults.Options);
        return cells.Where(c => c.Type == CellType.Parking).Select(c => new ParkingSlot
        {
            Id = Guid.CreateVersion7(), CommunityId = community.Id, Name = c.Label!, NormalizedName = Normalize.SlotKey(c.Label!), Row = c.Row, Col = c.Col,
        }).ToList();
    }

    private static List<StaticCell> LakeviewLayout()
    {
        var cells = new List<StaticCell> { new(0, 0, CellType.EntryGate, "In"), new(0, 8, CellType.ExitGate, "Out") };
        for (var c = 1; c <= 7; c++) cells.Add(new(0, c, CellType.Road, null));
        int[] bays = [1, 2, 3, 5, 6, 7];
        for (var i = 0; i < bays.Length; i++) cells.Add(new(1, bays[i], CellType.Parking, $"A-{i + 1:00}"));
        cells.Add(new(2, 0, CellType.Wall, null));
        cells.Add(new(2, 8, CellType.Wall, null));
        for (var c = 1; c <= 7; c++) cells.Add(new(2, c, c == 4 ? CellType.Pillar : CellType.Road, null));
        for (var i = 0; i < bays.Length; i++) cells.Add(new(3, bays[i], CellType.Parking, $"B-{i + 1:00}"));
        for (var c = 1; c <= 7; c++) cells.Add(new(4, c, CellType.Road, null));
        for (var i = 0; i < 5; i++) cells.Add(new(5, bays[i], CellType.Parking, $"C-{i + 1:00}"));
        cells.Add(new(5, 7, CellType.NoParking, "Loading"));
        for (var c = 0; c <= 8; c++) cells.Add(new(6, c, CellType.Wall, null));
        return cells;
    }

    private static List<StaticCell> TowerLayout()
    {
        var cells = new List<StaticCell> { new(0, 0, CellType.EntryGate, "Ramp") };
        for (var c = 1; c <= 7; c++) cells.Add(new(0, c, CellType.Parking, $"P1-{c:00}"));
        for (var c = 0; c <= 7; c++) cells.Add(new(1, c, c == 3 ? CellType.Pillar : CellType.Road, null));
        for (var c = 1; c <= 6; c++) cells.Add(new(2, c, CellType.Parking, $"P2-{c:00}"));
        cells.Add(new(2, 7, CellType.NoParking, "Visitors"));
        for (var c = 0; c <= 7; c++) cells.Add(new(3, c, CellType.Road, null));
        cells.Add(new(4, 7, CellType.ExitGate, "Exit"));
        for (var c = 0; c <= 6; c++) cells.Add(new(4, c, CellType.Wall, null));
        return cells;
    }
}
