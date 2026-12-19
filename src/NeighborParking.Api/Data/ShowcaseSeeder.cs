using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Data;

/// <summary>
/// Sample communities so a first-time visitor finds something to explore: housing colonies, offices and
/// free public lots, some open to everyone and some needing approval, with cars, bikes and CNGs parked.
/// The residents are fictional accounts nobody can sign in to (random password, reserved email domain).
/// Runs once: it does nothing if sample communities already exist.
/// </summary>
public sealed class ShowcaseSeeder(AppDbContext db, PasswordHasher hasher, ILogger<ShowcaseSeeder> logger)
{
    /// <summary>Sample residents use this reserved domain, which also tells the activity job whose cars it may move.</summary>
    public const string ResidentEmailDomain = "@residents.neighborparking.example";

    private enum Shape { Aisles, Basement, Street, Market }

    private sealed record Plan(string Name, string Code, string Description, string Address, JoinPolicy Policy, Shape Shape,
        int Rows, int Cols, int Members, double Occupancy, bool BikeHeavy = false);

    private static readonly Plan[] Plans =
    [
        new("Banani Lake View Apartments", "BANANI24", "Residents' parking court beside the lake. Open to every flat owner.",
            "Road 11, Banani, Dhaka", JoinPolicy.Open, Shape.Aisles, 7, 11, 14, 0.55),
        new("Uttara Sector 7 Housing Society", "UTTARA7S", "Gated colony parking. The society committee approves new members.",
            "Sector 7, Uttara, Dhaka", JoinPolicy.Approval, Shape.Aisles, 9, 12, 16, 0.6),
        new("Mirpur DOHS Residents' Parking", "MIRPURDH", "Shared street parking for Avenue 3. Join and park, no approval needed.",
            "Avenue 3, Mirpur DOHS, Dhaka", JoinPolicy.Open, Shape.Street, 5, 14, 12, 0.5),
        new("Bashundhara Block C Colony", "BASHUNDC", "Basement parking for Block C towers. Ask the admin to join.",
            "Block C, Bashundhara R/A, Dhaka", JoinPolicy.Approval, Shape.Basement, 9, 11, 13, 0.65),
        new("Dhanmondi 27 Office Tower", "DHAN27OF", "Basement parking for tenants of the tower. Staff only, approval required.",
            "Road 27, Dhanmondi, Dhaka", JoinPolicy.Approval, Shape.Basement, 8, 10, 11, 0.7),
        new("Gulshan Avenue Free Parking", "GULSHFRE", "Free public spots near the circle. Anyone can join and check in.",
            "Gulshan Avenue, Dhaka", JoinPolicy.Open, Shape.Street, 5, 12, 10, 0.45),
        new("GEC Circle Apartments", "GECCIRCL", "Apartment complex parking in Chattogram. Open to all residents.",
            "GEC Circle, Chattogram", JoinPolicy.Open, Shape.Aisles, 7, 9, 9, 0.5),
        new("Shyamoli Housing Colony", "SHYAMOLI", "Colony lot with a separate bike row. Membership is approved by the committee.",
            "Ring Road, Shyamoli, Dhaka", JoinPolicy.Approval, Shape.Market, 7, 12, 12, 0.55, BikeHeavy: true),
        new("Tejgaon Tech Park", "TEJGAONT", "Office park parking for every company in the building. Open sign-up.",
            "Tejgaon I/A, Dhaka", JoinPolicy.Open, Shape.Basement, 8, 12, 15, 0.6),
        new("Zindabazar Market Free Lot", "ZINDABZR", "Free market lot in Sylhet, mostly bikes and CNGs. Anyone can join.",
            "Zindabazar, Sylhet", JoinPolicy.Open, Shape.Market, 6, 11, 10, 0.5, BikeHeavy: true),
    ];

    private static readonly string[] FirstNames =
    [
        "Arif", "Sadia", "Imran", "Nabila", "Rakib", "Tasnim", "Mahmud", "Farzana", "Shakil", "Mithila",
        "Zahid", "Rumana", "Sabbir", "Tahmina", "Kamrul", "Ayesha", "Nayeem", "Shirin", "Fahim", "Lamia",
        "Rashed", "Jannat", "Sohel", "Priya", "Tanim", "Moushumi", "Asif", "Rupa", "Hasib", "Sumaiya",
        "Jubayer", "Nadia", "Mehedi", "Tania", "Saif", "Bristi", "Anik", "Afroza", "Robin", "Shanta",
    ];

    private static readonly string[] LastNames =
    [
        "Hossain", "Rahman", "Ahmed", "Chowdhury", "Islam", "Karim", "Uddin", "Akter", "Sarker", "Haque",
        "Kabir", "Mia", "Siddique", "Begum", "Alam", "Talukder", "Das", "Roy", "Khan", "Bhuiyan",
    ];

    private static readonly (VehicleType Type, int Weight, string[] Models)[] Vehicles =
    [
        (VehicleType.Car, 34, ["Toyota Axio", "Toyota Premio", "Toyota Corolla", "Honda Civic", "Toyota Allion", "Nissan Sunny"]),
        (VehicleType.Suv, 12, ["Toyota Prado", "Mitsubishi Pajero", "Honda CR-V", "Toyota Harrier"]),
        (VehicleType.Microbus, 8, ["Toyota Hiace", "Toyota Noah", "Nissan Caravan"]),
        (VehicleType.Motorcycle, 26, ["Yamaha FZ", "Bajaj Pulsar", "Honda Hornet", "Suzuki Gixxer", "TVS Apache"]),
        (VehicleType.Bicycle, 7, ["Phoenix", "Veloce Legion", "Duranta"]),
        (VehicleType.Cng, 8, ["Bajaj RE CNG", "TVS King CNG"]),
        (VehicleType.Truck, 5, ["Tata Ace", "Isuzu D-Max", "Mahindra Pickup"]),
    ];

    private static readonly string[] Cities = ["DHAKA", "DHAKA", "DHAKA", "CTG", "SYLHET", "GAZIPUR"];
    private static readonly string[] PlateSeries = ["GA", "KHA", "GHA", "CHA", "HA", "LA"];

    public async Task SeedAsync(CancellationToken ct)
    {
        if (await db.Communities.AnyAsync(c => c.IsSample, ct))
        {
            logger.LogInformation("Sample communities already exist; skipping showcase seed.");
            return;
        }

        var rng = new Random(2026); // deterministic: the same sample world every time
        var now = DateTime.UtcNow;

        // One hash of a random secret for everybody: these accounts can never be signed in to.
        var unusableHash = hasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var residents = new List<User>();
        for (var i = 0; i < 48; i++)
        {
            var first = FirstNames[i % FirstNames.Length];
            var last = LastNames[(i * 7 + i / FirstNames.Length) % LastNames.Length];
            var (type, model) = PickVehicle(rng, bikeHeavy: false);
            var email = $"{first}.{last}.{i + 1}{ResidentEmailDomain}".ToLowerInvariant();
            residents.Add(new User
            {
                Id = Guid.CreateVersion7(), FullName = $"{first} {last}", Email = email, NormalizedEmail = email,
                PasswordHash = unusableHash, Phone = $"+88017{rng.Next(10000000, 99999999)}",
                VehicleName = model, VehicleType = type, LicensePlate = Plate(rng, type),
                CreatedAt = now.AddDays(-rng.Next(30, 120)), UpdatedAt = now,
            });
        }
        db.Users.AddRange(residents);

        foreach (var plan in Plans)
        {
            var members = residents.OrderBy(_ => rng.Next()).Take(plan.Members).ToList();
            if (plan.BikeHeavy)
            {
                // Market lots see mostly two- and three-wheelers: reassign a share of their members' vehicles.
                foreach (var m in members.Where((_, i) => i % 3 != 0))
                {
                    if (m.VehicleType is VehicleType.Car or VehicleType.Suv or VehicleType.Microbus or VehicleType.Truck)
                    {
                        (m.VehicleType, m.VehicleName) = PickVehicle(rng, bikeHeavy: true);
                        m.LicensePlate = Plate(rng, m.VehicleType);
                    }
                }
            }

            var owner = members[0];
            var created = now.AddDays(-rng.Next(20, 90));
            var community = new Community
            {
                Id = Guid.CreateVersion7(), Name = plan.Name, Code = plan.Code, Description = plan.Description, Address = plan.Address,
                OwnerUserId = owner.Id, GridRows = plan.Rows, GridCols = plan.Cols, JoinPolicy = plan.Policy, IsSample = true,
                LayoutVersion = 2, CreatedAt = created, UpdatedAt = created,
            };
            db.Communities.Add(community);

            for (var i = 0; i < members.Count; i++)
            {
                var role = i == 0 ? MembershipRole.Owner : i == 1 ? MembershipRole.Admin : MembershipRole.Member;
                var joined = created.AddDays(rng.Next(0, 15));
                db.Memberships.Add(new Membership
                {
                    Id = Guid.CreateVersion7(), CommunityId = community.Id, UserId = members[i].Id, Role = role,
                    Status = MembershipStatus.Approved, RequestedAt = joined, DecidedAt = joined, DecidedByUserId = owner.Id,
                    CreatedAt = joined, UpdatedAt = joined,
                });
            }

            var cells = Layout(plan);
            community.LayoutJson = JsonSerializer.Serialize(cells.Where(c => c.Type != CellType.Parking).ToList(), JsonDefaults.Options);
            var slots = cells.Where(c => c.Type == CellType.Parking).Select(c => new ParkingSlot
            {
                Id = Guid.CreateVersion7(), CommunityId = community.Id, Name = c.Label!, NormalizedName = Normalize.SlotKey(c.Label!),
                Row = c.Row, Col = c.Col, CreatedAt = created, UpdatedAt = created,
            }).ToList();
            db.ParkingSlots.AddRange(slots);

            db.AuditLogs.Add(new AuditLog { Id = Guid.CreateVersion7(), CommunityId = community.Id, ActorUserId = owner.Id, Action = AuditActions.CommunityCreated, CreatedAt = created });
            db.AuditLogs.Add(new AuditLog { Id = Guid.CreateVersion7(), CommunityId = community.Id, ActorUserId = owner.Id, Action = AuditActions.LayoutUpdated, CreatedAt = created.AddMinutes(12) });
            await db.SaveChangesAsync(ct);

            // Park some of the members in random free spots.
            var parkers = members.OrderBy(_ => rng.Next()).Take(Math.Min(members.Count, (int)Math.Round(slots.Count * plan.Occupancy))).ToList();
            var freeSlots = slots.OrderBy(_ => rng.Next()).ToList();
            for (var i = 0; i < parkers.Count && i < freeSlots.Count; i++)
            {
                Park(community, freeSlots[i], parkers[i], now.AddMinutes(-rng.Next(5, 600)));
            }
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Created {Count} sample communities with {Residents} sample residents.", Plans.Length, residents.Count);
    }

    internal void Park(Community community, ParkingSlot slot, User user, DateTime at)
    {
        var occupancy = new Occupancy
        {
            Id = Guid.CreateVersion7(), CommunityId = community.Id, ParkingSlotId = slot.Id, UserId = user.Id,
            SlotNameSnapshot = slot.Name, VehicleNameSnapshot = user.VehicleName, VehicleTypeSnapshot = user.VehicleType,
            LicensePlateSnapshot = user.LicensePlate, CheckInType = CheckInType.Self, CheckedInAt = at, CheckedInByUserId = user.Id,
            CreatedAt = at, UpdatedAt = at,
        };
        db.Occupancies.Add(occupancy);
        slot.Status = SlotStatus.Occupied;
        slot.OccupiedByUserId = user.Id;
        slot.ActiveOccupancyId = occupancy.Id;
        community.MapVersion++;
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.CreateVersion7(), CommunityId = community.Id, ActorUserId = user.Id, Action = AuditActions.CheckIn,
            TargetUserId = user.Id, TargetSlotId = slot.Id, TargetOccupancyId = occupancy.Id, CreatedAt = at,
        });
    }

    private static (VehicleType, string) PickVehicle(Random rng, bool bikeHeavy)
    {
        var options = bikeHeavy
            ? Vehicles.Where(v => v.Type is VehicleType.Motorcycle or VehicleType.Bicycle or VehicleType.Cng).ToArray()
            : Vehicles;
        var roll = rng.Next(options.Sum(v => v.Weight));
        foreach (var v in options)
        {
            if (roll < v.Weight) return (v.Type, v.Models[rng.Next(v.Models.Length)]);
            roll -= v.Weight;
        }
        return (VehicleType.Car, "Toyota Axio");
    }

    private static string Plate(Random rng, VehicleType type) => type == VehicleType.Bicycle
        ? $"CYCLE-{rng.Next(100, 999)}"
        : $"{Cities[rng.Next(Cities.Length)]}-{PlateSeries[rng.Next(PlateSeries.Length)]}-{rng.Next(11, 99)}-{rng.Next(1000, 9999)}";

    // ---------- Layouts: the same shapes the designer's templates produce ----------

    private static List<StaticCell> Layout(Plan plan) => plan.Shape switch
    {
        Shape.Aisles => Aisles(plan.Rows, plan.Cols),
        Shape.Basement => Basement(plan.Rows, plan.Cols),
        Shape.Street => Street(plan.Rows, plan.Cols),
        _ => Market(plan.Rows, plan.Cols),
    };

    private static string RowLetter(int i) => ((char)('A' + i)).ToString();

    /// <summary>Road along the top with gates at both ends, then alternating rows of bays and driving aisles.</summary>
    private static List<StaticCell> Aisles(int rows, int cols)
    {
        var cells = new List<StaticCell> { new(0, 0, CellType.EntryGate, "In"), new(0, cols - 1, CellType.ExitGate, "Out") };
        for (var c = 1; c < cols - 1; c++) cells.Add(new(0, c, CellType.Road, null));
        var bayRow = 0;
        for (var r = 1; r < rows; r++)
        {
            var isBays = r % 2 == 1;
            var n = 0;
            for (var c = 0; c < cols; c++)
            {
                if (isBays)
                {
                    if (c == 0 || c == cols - 1) cells.Add(new(r, c, CellType.Wall, null));
                    else cells.Add(new(r, c, CellType.Parking, $"{RowLetter(bayRow)}-{++n:00}"));
                }
                else
                {
                    cells.Add(new(r, c, c == cols / 2 && r % 4 == 0 ? CellType.Pillar : CellType.Road, null));
                }
            }
            if (isBays) bayRow++;
        }
        return cells;
    }

    /// <summary>Walled basement: ramp in and out, bays along the walls and both sides of a central aisle, pillars.</summary>
    private static List<StaticCell> Basement(int rows, int cols)
    {
        var cells = new List<StaticCell>();
        var counters = new Dictionary<string, int>();
        string Next(string prefix) => $"{prefix}-{counters[prefix] = counters.GetValueOrDefault(prefix) + 1:00}";
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var edge = r == 0 || r == rows - 1 || c == 0 || c == cols - 1;
                if (edge)
                {
                    if (r == 0 && c == 1) cells.Add(new(r, c, CellType.EntryGate, "Ramp"));
                    else if (r == rows - 1 && c == cols - 2) cells.Add(new(r, c, CellType.ExitGate, "Exit"));
                    else cells.Add(new(r, c, CellType.Wall, null));
                }
                else if (r == 1 || r == rows - 2)
                {
                    cells.Add(new(r, c, CellType.Parking, Next(r == 1 ? "B1" : "B4")));
                }
                else if (r == rows / 2 || r == rows / 2 - 1)
                {
                    cells.Add(c % 4 == 0 ? new(r, c, CellType.Pillar, null) : new(r, c, CellType.Parking, Next(r == rows / 2 ? "B3" : "B2")));
                }
                else
                {
                    cells.Add(new(r, c, CellType.Road, null));
                }
            }
        }
        return cells;
    }

    /// <summary>A street: footpath, a parking lane on each side of a two-lane road.</summary>
    private static List<StaticCell> Street(int rows, int cols)
    {
        var cells = new List<StaticCell>();
        var mid = rows / 2;
        for (var c = 0; c < cols; c++)
        {
            cells.Add(new(0, c, CellType.Wall, null));
            cells.Add(new(rows - 1, c, CellType.Wall, null));
            var bay = c % 5 == 4;
            cells.Add(bay ? new(1, c, CellType.NoParking, "Bus") : new(1, c, CellType.Parking, $"N-{c + 1:00}"));
            cells.Add(bay ? new(rows - 2, c, CellType.NoParking, null) : new(rows - 2, c, CellType.Parking, $"S-{c + 1:00}"));
            for (var r = 2; r < rows - 2; r++)
            {
                if (c == 0 && r == mid) cells.Add(new(r, c, CellType.EntryGate, "In"));
                else if (c == cols - 1 && r == mid) cells.Add(new(r, c, CellType.ExitGate, "Out"));
                else cells.Add(new(r, c, CellType.Road, null));
            }
        }
        return cells;
    }

    /// <summary>A market lot: car bays at the back, a dense bike/CNG row near the gate.</summary>
    private static List<StaticCell> Market(int rows, int cols)
    {
        var cells = new List<StaticCell> { new(0, 0, CellType.EntryGate, "Gate") };
        for (var c = 1; c < cols; c++) cells.Add(new(0, c, CellType.Road, null));
        for (var r = 1; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                if (r == rows - 1)
                {
                    cells.Add(c == cols - 1 ? new(r, c, CellType.ExitGate, "Exit") : new(r, c, CellType.Wall, null));
                }
                else if (r % 2 == 0)
                {
                    cells.Add(new(r, c, CellType.Road, null));
                }
                else if (c == 0)
                {
                    cells.Add(new(r, c, CellType.Wall, null));
                }
                else
                {
                    var prefix = r == 1 ? "BK" : RowLetter(r / 2 - 1);
                    cells.Add(new(r, c, CellType.Parking, $"{prefix}-{c:00}"));
                }
            }
        }
        return cells;
    }
}
