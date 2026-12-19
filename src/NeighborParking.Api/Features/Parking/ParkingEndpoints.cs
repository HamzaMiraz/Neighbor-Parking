using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;
using Npgsql;

namespace NeighborParking.Api.Features.Parking;

public sealed record ForceCheckInRequest(Guid UserId);

/// <summary>
/// Occupant details shaped by viewer. Every member sees name, vehicle and time; the occupant also sees
/// their plate; owners/admins additionally see contact details and how the check-in happened.
/// </summary>
public sealed record OccupantDto(
    Guid UserId, string FullName, string VehicleName, DateTime CheckedInAt, bool IsMe,
    string? LicensePlate = null, string? Email = null, string? Phone = null, CheckInType? CheckInType = null, Guid? OccupancyId = null,
    VehicleType VehicleType = VehicleType.Car);

public sealed record CellDto(int Row, int Col, CellType Type, string? Label = null, Guid? SlotId = null, SlotStatus? Status = null, OccupantDto? Occupant = null);

public sealed record MapDto(
    Guid CommunityId, string Name, string Code, string? Address, MembershipRole ViewerRole, Guid ViewerUserId, Guid? ViewerActiveSlotId,
    int Rows, int Cols, int LayoutVersion, long MapVersion, IReadOnlyList<CellDto> Cells);

public sealed record OccupancyDto(
    Guid Id, Guid SlotId, string SlotName, Guid UserId, string FullName, string VehicleName, string? LicensePlate,
    CheckInType CheckInType, DateTime CheckedInAt, string? CheckedInByName,
    DateTime? CheckedOutAt, CheckoutType? CheckoutType, string? CheckedOutByName);

public sealed record AuditEntryDto(Guid Id, string Action, DateTime CreatedAt, Guid ActorUserId, string ActorName,
    Guid? TargetUserId, string? TargetName, Guid? TargetSlotId, string? TargetSlotName, JsonElement? Metadata);

public sealed record OccupancyResultDto(Guid OccupancyId, Guid SlotId, string SlotName, Guid UserId, SlotStatus Status, long MapVersion, DateTime At);

public static class ParkingEndpoints
{
    public static void MapParkingEndpoints(this IEndpointRouteBuilder api)
    {
        var c = api.MapGroup("/communities/{communityId:guid}").WithTags("Parking");
        c.MapGet("/map", GetMap);
        c.MapGet("/slots/{slotId:guid}", GetSlot);
        c.MapPost("/slots/{slotId:guid}/check-in", CheckIn);
        c.MapPost("/slots/{slotId:guid}/check-out", CheckOut);
        c.MapPost("/slots/{slotId:guid}/force-check-in", ForceCheckIn);
        c.MapPost("/slots/{slotId:guid}/force-check-out", ForceCheckOut);
        c.MapGet("/occupancies/active", ActiveOccupancies);
        c.MapGet("/occupancies/history", History);
        c.MapGet("/audit", Audit);

        api.MapGet("/me/occupancies", MyOccupancies).WithTags("Profile");
    }

    // ---------- Map ----------

    private static async Task<IResult> GetMap(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewerId = http.User.UserId();
        var viewer = await gate.RequireAsync(communityId, viewerId, Requirement.Member, ct);
        return Results.Ok(await BuildMap(db, viewer, ct));
    }

    /// <summary>Merges the static layout JSON with the relational parking slots into one unified, role-shaped map.</summary>
    internal static async Task<MapDto> BuildMap(AppDbContext db, Membership viewer, CancellationToken ct)
    {
        var community = await db.Communities.AsNoTracking().SingleAsync(c => c.Id == viewer.CommunityId, ct);
        var isAdmin = viewer.Role.IsAdmin();

        var slots = await db.ParkingSlots.AsNoTracking()
            .Where(s => s.CommunityId == community.Id && s.ArchivedAt == null)
            .Select(s => new
            {
                s.Id, s.Name, s.Row, s.Col, s.Status, s.OccupiedByUserId, s.ActiveOccupancyId,
                Occupant = s.OccupiedBy == null ? null : new { s.OccupiedBy.FullName, s.OccupiedBy.Email, s.OccupiedBy.Phone },
                Occupancy = db.Occupancies.Where(o => o.Id == s.ActiveOccupancyId)
                    .Select(o => new { o.CheckedInAt, o.VehicleNameSnapshot, o.VehicleTypeSnapshot, o.LicensePlateSnapshot, o.CheckInType }).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var cells = new List<CellDto>(slots.Count + 64);
        foreach (var cell in ParseStaticCells(community.LayoutJson))
        {
            if (cell.Row < community.GridRows && cell.Col < community.GridCols)
            {
                cells.Add(new CellDto(cell.Row, cell.Col, cell.Type, cell.Label));
            }
        }

        Guid? viewerSlot = null;
        foreach (var s in slots)
        {
            OccupantDto? occupant = null;
            if (s.OccupiedByUserId is { } occupantId && s.Occupant is not null && s.Occupancy is not null)
            {
                var isMe = occupantId == viewer.UserId;
                if (isMe) viewerSlot = s.Id;
                var vt = s.Occupancy.VehicleTypeSnapshot;
                occupant = isAdmin
                    ? new OccupantDto(occupantId, s.Occupant.FullName, s.Occupancy.VehicleNameSnapshot, s.Occupancy.CheckedInAt, isMe,
                        s.Occupancy.LicensePlateSnapshot, s.Occupant.Email, s.Occupant.Phone, s.Occupancy.CheckInType, s.ActiveOccupancyId, vt)
                    : isMe
                        ? new OccupantDto(occupantId, s.Occupant.FullName, s.Occupancy.VehicleNameSnapshot, s.Occupancy.CheckedInAt, true,
                            s.Occupancy.LicensePlateSnapshot, CheckInType: s.Occupancy.CheckInType, OccupancyId: s.ActiveOccupancyId, VehicleType: vt)
                        : new OccupantDto(occupantId, s.Occupant.FullName, s.Occupancy.VehicleNameSnapshot, s.Occupancy.CheckedInAt, false, VehicleType: vt);
            }
            cells.Add(new CellDto(s.Row, s.Col, CellType.Parking, s.Name, s.Id, s.Status, occupant));
        }

        cells.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));
        return new MapDto(community.Id, community.Name, community.Code, community.Address, viewer.Role, viewer.UserId, viewerSlot,
            community.GridRows, community.GridCols, community.LayoutVersion, community.MapVersion, cells);
    }

    internal static List<StaticCell> ParseStaticCells(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<List<StaticCell>>(json, JsonDefaults.Options) ?? [];
    }

    private static async Task<IResult> GetSlot(Guid communityId, Guid slotId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewer = await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Member, ct);
        var map = await BuildMap(db, viewer, ct);
        var cell = map.Cells.FirstOrDefault(c => c.SlotId == slotId)
            ?? throw AppException.NotFound(ErrorCodes.SlotNotFound, "This parking spot no longer exists.");

        List<OccupancyDto>? recent = null;
        if (viewer.Role.IsAdmin())
        {
            recent = await OccupancyQuery(db, communityId).Where(o => o.ParkingSlotId == slotId)
                .OrderByDescending(o => o.CheckedInAt).Take(5).Select(ToDto(db, true, viewer.UserId)).ToListAsync(ct);
        }
        return Results.Ok(new { slot = cell, mapVersion = map.MapVersion, recentOccupancies = recent });
    }

    // ---------- Occupancy commands ----------

    private static async Task<IResult> CheckIn(Guid communityId, Guid slotId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        return await DoCheckIn(communityId, slotId, targetUserId: userId, actorId: userId, CheckInType.Self, db, gate, realtime, ct);
    }

    private static async Task<IResult> ForceCheckIn(Guid communityId, Guid slotId, ForceCheckInRequest body, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        if (body.UserId == Guid.Empty)
        {
            throw AppException.Validation(new Dictionary<string, string[]> { ["userId"] = ["Choose a member to assign."] });
        }
        return await DoCheckIn(communityId, slotId, body.UserId, http.User.UserId(), CheckInType.AdminForce, db, gate, realtime, ct);
    }

    /// <summary>
    /// Transactional check-in: lock community → verify actor and target memberships → verify slot and
    /// one-spot-per-user rule → insert occupancy and mark slot occupied → commit → broadcast.
    /// </summary>
    internal static async Task<IResult> DoCheckIn(Guid communityId, Guid slotId, Guid targetUserId, Guid actorId, CheckInType type,
        AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, _) = await gate.LockAndRequireAsync(communityId, actorId, type == CheckInType.AdminForce ? Requirement.Admin : Requirement.Member, ct);

        var target = await db.Memberships.Include(m => m.User)
            .SingleOrDefaultAsync(m => m.CommunityId == communityId && m.UserId == targetUserId, ct);
        if (target is null || target.Status != MembershipStatus.Approved)
        {
            throw AppException.Conflict(ErrorCodes.MembershipRequired, "The selected person is not an approved member of this community.");
        }

        var slot = await db.ParkingSlots.SingleOrDefaultAsync(s => s.Id == slotId && s.CommunityId == communityId && s.ArchivedAt == null, ct)
            ?? throw AppException.NotFound(ErrorCodes.SlotNotFound, "This parking spot does not exist.");

        var existing = await db.Occupancies.SingleOrDefaultAsync(o => o.CommunityId == communityId && o.UserId == targetUserId && o.CheckedOutAt == null, ct);
        if (existing is not null)
        {
            if (existing.ParkingSlotId == slotId && type == CheckInType.Self)
            {
                // Idempotent retry of a request that already succeeded.
                return Results.Ok(new { occupancy = new OccupancyResultDto(existing.Id, slotId, slot.Name, targetUserId, SlotStatus.Occupied, community.MapVersion, existing.CheckedInAt) });
            }
            throw AppException.Conflict(ErrorCodes.UserAlreadyParked, type == CheckInType.Self
                ? "You are already parked in this community. Check out of your current spot first."
                : $"{target.User.FullName} is already parked in this community.");
        }
        if (slot.Status != SlotStatus.Available)
        {
            throw AppException.Conflict(ErrorCodes.SlotAlreadyOccupied, "Someone just took this spot. Please choose another one.");
        }

        var now = DateTime.UtcNow;
        var occupancy = new Occupancy
        {
            Id = Guid.CreateVersion7(),
            CommunityId = communityId,
            ParkingSlotId = slotId,
            UserId = targetUserId,
            SlotNameSnapshot = slot.Name,
            VehicleNameSnapshot = target.User.VehicleName,
            VehicleTypeSnapshot = target.User.VehicleType,
            LicensePlateSnapshot = target.User.LicensePlate,
            CheckInType = type,
            CheckedInAt = now,
            CheckedInByUserId = actorId,
        };
        db.Occupancies.Add(occupancy);
        await db.SaveChangesAsync(ct);

        slot.Status = SlotStatus.Occupied;
        slot.OccupiedByUserId = targetUserId;
        slot.ActiveOccupancyId = occupancy.Id;
        community.MapVersion++;
        db.Audit(communityId, actorId, type == CheckInType.Self ? AuditActions.CheckIn : AuditActions.ForceCheckIn,
            targetUserId: targetUserId, targetSlotId: slotId, targetOccupancyId: occupancy.Id, metadata: new { slot = slot.Name });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Unreachable while the community lock is held; the partial unique indexes are the last line of defence.
            throw AppException.Conflict(ErrorCodes.SlotAlreadyOccupied, "This spot or member already has an active occupancy.");
        }

        await realtime.PublishAsync(new CommunityBroadcast(communityId, new RealtimeEvent
        {
            Type = RealtimeEventTypes.SlotOccupied,
            CommunityId = communityId,
            SlotId = slotId,
            MapVersion = community.MapVersion,
            Data = new
            {
                status = SlotStatus.Occupied,
                occupant = new OccupantSummary(targetUserId, target.User.FullName, target.User.VehicleName, now, target.User.VehicleType),
            },
        }));
        return Results.Created($"/api/v1/communities/{communityId}/slots/{slotId}",
            new { occupancy = new OccupancyResultDto(occupancy.Id, slotId, slot.Name, targetUserId, SlotStatus.Occupied, community.MapVersion, now) });
    }

    private static Task<IResult> CheckOut(Guid communityId, Guid slotId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        DoCheckOut(communityId, slotId, http.User.UserId(), force: false, db, gate, realtime, ct);

    private static Task<IResult> ForceCheckOut(Guid communityId, Guid slotId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        DoCheckOut(communityId, slotId, http.User.UserId(), force: true, db, gate, realtime, ct);

    internal static async Task<IResult> DoCheckOut(Guid communityId, Guid slotId, Guid actorId, bool force,
        AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, _) = await gate.LockAndRequireAsync(communityId, actorId, force ? Requirement.Admin : Requirement.Member, ct);
        var slot = await db.ParkingSlots.SingleOrDefaultAsync(s => s.Id == slotId && s.CommunityId == communityId && s.ArchivedAt == null, ct)
            ?? throw AppException.NotFound(ErrorCodes.SlotNotFound, "This parking spot does not exist.");
        if (slot.Status != SlotStatus.Occupied || slot.ActiveOccupancyId is null)
        {
            throw AppException.Conflict(ErrorCodes.SlotNotOccupied, "This spot is already free.");
        }
        if (!force && slot.OccupiedByUserId != actorId)
        {
            throw AppException.Forbidden(ErrorCodes.NotSlotOccupant, "Only the person parked here can check out of this spot.");
        }

        var occupancy = await db.Occupancies.SingleAsync(o => o.Id == slot.ActiveOccupancyId, ct);
        occupancy.CheckedOutAt = DateTime.UtcNow;
        occupancy.CheckedOutByUserId = actorId;
        occupancy.CheckoutType = force ? CheckoutType.AdminForce : CheckoutType.Self;
        slot.Status = SlotStatus.Available;
        slot.OccupiedByUserId = null;
        slot.ActiveOccupancyId = null;
        community.MapVersion++;
        db.Audit(communityId, actorId, force ? AuditActions.ForceCheckOut : AuditActions.CheckOut,
            targetUserId: occupancy.UserId, targetSlotId: slotId, targetOccupancyId: occupancy.Id,
            metadata: new { slot = slot.Name, minutes = (int)(occupancy.CheckedOutAt.Value - occupancy.CheckedInAt).TotalMinutes });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync(new CommunityBroadcast(communityId, new RealtimeEvent
        {
            Type = RealtimeEventTypes.SlotReleased,
            CommunityId = communityId,
            SlotId = slotId,
            MapVersion = community.MapVersion,
            Data = new { status = SlotStatus.Available },
        }));
        return Results.Ok(new { occupancy = new OccupancyResultDto(occupancy.Id, slotId, slot.Name, occupancy.UserId, SlotStatus.Available, community.MapVersion, occupancy.CheckedOutAt.Value) });
    }

    // ---------- Queries ----------

    private static async Task<IResult> ActiveOccupancies(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewer = await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Member, ct);
        var isAdmin = viewer.Role.IsAdmin();
        var items = await OccupancyQuery(db, communityId).Where(o => o.CheckedOutAt == null)
            .OrderBy(o => o.SlotNameSnapshot).Select(ToDto(db, isAdmin, viewer.UserId)).ToListAsync(ct);
        return Results.Ok(new { occupancies = items });
    }

    /// <summary>Paged occupancy history. Admins see everyone (optionally filtered by user); members see only their own.</summary>
    private static async Task<IResult> History(Guid communityId, int? page, int? pageSize, Guid? userId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewer = await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Member, ct);
        var isAdmin = viewer.Role.IsAdmin();
        var (p, size) = Paging.Clamp(page, pageSize);
        var query = OccupancyQuery(db, communityId);
        if (!isAdmin) query = query.Where(o => o.UserId == viewer.UserId);
        else if (userId is { } filter) query = query.Where(o => o.UserId == filter);

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(o => o.CheckedInAt).Skip((p - 1) * size).Take(size).Select(ToDto(db, isAdmin, viewer.UserId)).ToListAsync(ct);
        return Results.Ok(new PagedResult<OccupancyDto>(items, p, size, total));
    }

    private static async Task<IResult> MyOccupancies(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = http.User.UserId();
        return Results.Ok(new { occupancies = await Communities.CommunityEndpoints.MyActiveParking(db, userId, ct) });
    }

    private static async Task<IResult> Audit(Guid communityId, int? page, int? pageSize, string? action, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Admin, ct);
        var (p, size) = Paging.Clamp(page, pageSize, 30);
        var query = db.AuditLogs.AsNoTracking().Where(a => a.CommunityId == communityId);
        if (!string.IsNullOrWhiteSpace(action)) { var wanted = action.Trim().ToUpperInvariant(); query = query.Where(a => a.Action == wanted); }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.CreatedAt).Skip((p - 1) * size).Take(size)
            .Select(a => new
            {
                a.Id, a.Action, a.CreatedAt, a.ActorUserId, a.TargetUserId, a.TargetSlotId, a.MetadataJson,
                ActorName = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.FullName).FirstOrDefault(),
                TargetName = db.Users.Where(u => u.Id == a.TargetUserId).Select(u => u.FullName).FirstOrDefault(),
                SlotName = db.ParkingSlots.Where(s => s.Id == a.TargetSlotId).Select(s => s.Name).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var items = rows.Select(r => new AuditEntryDto(r.Id, r.Action, r.CreatedAt, r.ActorUserId, r.ActorName ?? "Unknown",
            r.TargetUserId, r.TargetName, r.TargetSlotId, r.SlotName,
            r.MetadataJson is null ? null : JsonDocument.Parse(r.MetadataJson).RootElement.Clone())).ToList();
        return Results.Ok(new PagedResult<AuditEntryDto>(items, p, size, total));
    }

    private static IQueryable<Occupancy> OccupancyQuery(AppDbContext db, Guid communityId) =>
        db.Occupancies.AsNoTracking().Where(o => o.CommunityId == communityId);

    /// <summary>Projects an occupancy. The license plate is included for admins and for the occupant themself.</summary>
    private static System.Linq.Expressions.Expression<Func<Occupancy, OccupancyDto>> ToDto(AppDbContext db, bool isAdmin, Guid viewerId) => o => new OccupancyDto(
        o.Id, o.ParkingSlotId, o.SlotNameSnapshot, o.UserId, o.User.FullName, o.VehicleNameSnapshot,
        isAdmin || o.UserId == viewerId ? o.LicensePlateSnapshot : null,
        o.CheckInType, o.CheckedInAt,
        db.Users.Where(u => u.Id == o.CheckedInByUserId).Select(u => u.FullName).FirstOrDefault(),
        o.CheckedOutAt, o.CheckoutType,
        db.Users.Where(u => u.Id == o.CheckedOutByUserId).Select(u => u.FullName).FirstOrDefault());
}
