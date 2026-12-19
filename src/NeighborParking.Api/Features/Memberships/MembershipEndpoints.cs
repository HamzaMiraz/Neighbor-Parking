using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Features.Memberships;

public sealed record ReasonRequest(string? Reason);
public sealed record ChangeRoleRequest(string? Role);
public sealed record TransferOwnershipRequest(Guid MembershipId);

public sealed record ActiveSlotDto(Guid SlotId, string SlotName, DateTime CheckedInAt);

/// <summary>
/// A member as seen by the viewer. Regular members get name, vehicle and role only; contact details,
/// license plate, status, dates and current spot are filled in for owners/admins (and for the viewer's own row).
/// </summary>
public sealed record MemberDto(
    Guid MembershipId, Guid UserId, string FullName, string VehicleName, MembershipRole Role, bool IsMe,
    string? Email = null, string? Phone = null, string? LicensePlate = null,
    MembershipStatus? Status = null, DateTime? JoinedAt = null, DateTime? RequestedAt = null, string? StatusReason = null,
    ActiveSlotDto? ActiveSlot = null, VehicleType VehicleType = VehicleType.Car);

public sealed record JoinRequestDto(Guid MembershipId, Guid UserId, string FullName, string Email, string Phone, string VehicleName, string LicensePlate, DateTime RequestedAt);

public static class MembershipEndpoints
{
    public static void MapMembershipEndpoints(this IEndpointRouteBuilder api)
    {
        var c = api.MapGroup("/communities/{communityId:guid}").WithTags("Memberships");
        c.MapPost("/join-requests", RequestJoin);
        c.MapDelete("/join-requests/mine", CancelOwnRequest);
        c.MapGet("/join-requests", ListRequests);
        c.MapPost("/join-requests/{membershipId:guid}/approve", Approve);
        c.MapPost("/join-requests/{membershipId:guid}/reject", Reject);
        c.MapGet("/members", ListMembers);
        c.MapPost("/members/{membershipId:guid}/remove", Remove);
        c.MapPost("/members/{membershipId:guid}/ban", Ban);
        c.MapPost("/members/{membershipId:guid}/unban", Unban);
        c.MapPatch("/members/{membershipId:guid}/role", ChangeRole);
        c.MapPost("/ownership/transfer", TransferOwnership);
        c.MapPost("/leave", Leave);
    }

    // ---------- Join requests ----------

    private static async Task<IResult> RequestJoin(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var community = await gate.LockCommunityAsync(communityId, ct);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.CommunityId == communityId && m.UserId == userId, ct);
        var now = DateTime.UtcNow;

        if (membership is null)
        {
            membership = new Membership { Id = Guid.CreateVersion7(), CommunityId = communityId, UserId = userId };
            db.Memberships.Add(membership);
        }
        else
        {
            switch (membership.Status)
            {
                case MembershipStatus.Banned:
                    throw AppException.Forbidden(ErrorCodes.MembershipBanned, "You cannot request access to this community.");
                case MembershipStatus.Approved:
                    throw AppException.Conflict(ErrorCodes.AlreadyMember, "You are already a member of this community.");
                case MembershipStatus.Pending:
                    // Idempotent: a repeated click returns the existing request.
                    return Results.Ok(new { membershipId = membership.Id, status = membership.Status });
            }
        }

        // New request, or a re-request after rejection, leaving or removal: reopen the single membership record.
        // Open communities admit the person straight away; the others queue the request for an administrator.
        var open = community.JoinPolicy == JoinPolicy.Open;
        membership.Role = MembershipRole.Member;
        membership.Status = open ? MembershipStatus.Approved : MembershipStatus.Pending;
        membership.RequestedAt = now;
        membership.DecidedAt = open ? now : null;
        membership.DecidedByUserId = null;
        membership.StatusReason = null;
        db.Audit(communityId, userId, open ? AuditActions.JoinedOpenCommunity : AuditActions.JoinRequested, targetUserId: userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync(new CommunityBroadcast(communityId, MembershipEvent(communityId, membership.Id, open ? "MEMBER_JOINED" : "JOIN_REQUESTED")));
        return Results.Created($"/api/v1/communities/{communityId}/join-requests/mine", new { membershipId = membership.Id, status = membership.Status });
    }

    private static async Task<IResult> CancelOwnRequest(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await gate.LockCommunityAsync(communityId, ct);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.CommunityId == communityId && m.UserId == userId && m.Status == MembershipStatus.Pending, ct)
            ?? throw AppException.NotFound(ErrorCodes.RequestNotFound, "You have no pending request for this community.");
        membership.Status = MembershipStatus.Left;
        membership.StatusReason = "Request withdrawn";
        membership.DecidedAt = DateTime.UtcNow;
        db.Audit(communityId, userId, AuditActions.JoinRequestCancelled, targetUserId: userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await realtime.PublishAsync(new CommunityBroadcast(communityId, MembershipEvent(communityId, membership.Id, "JOIN_REQUEST_CANCELLED")));
        return Results.NoContent();
    }

    private static async Task<IResult> ListRequests(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        await gate.RequireAsync(communityId, http.User.UserId(), Requirement.Admin, ct);
        var requests = await db.Memberships.AsNoTracking()
            .Where(m => m.CommunityId == communityId && m.Status == MembershipStatus.Pending)
            .OrderBy(m => m.RequestedAt)
            .Select(m => new JoinRequestDto(m.Id, m.UserId, m.User.FullName, m.User.Email, m.User.Phone, m.User.VehicleName, m.User.LicensePlate, m.RequestedAt))
            .ToListAsync(ct);
        return Results.Ok(new { requests });
    }

    private static Task<IResult> Approve(Guid communityId, Guid membershipId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        Decide(communityId, membershipId, approve: true, reason: null, http, db, gate, realtime, ct);

    private static Task<IResult> Reject(Guid communityId, Guid membershipId, ReasonRequest? body, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        Decide(communityId, membershipId, approve: false, reason: body?.Reason, http, db, gate, realtime, ct);

    private static async Task<IResult> Decide(Guid communityId, Guid membershipId, bool approve, string? reason, HttpContext http, AppDbContext db,
        CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        reason = ValidReason(reason);
        var status = await DecideCore(communityId, membershipId, approve, reason, http.User.UserId(), db, gate, realtime, ct);
        return Results.Ok(new { membershipId, status });
    }

    /// <summary>Approves or rejects a pending request as <paramref name="actorId"/> (also used by the sample-community admins).</summary>
    internal static async Task<MembershipStatus> DecideCore(Guid communityId, Guid membershipId, bool approve, string? reason, Guid actorId,
        AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await gate.LockAndRequireAsync(communityId, actorId, Requirement.Admin, ct);
        var target = await db.Memberships.SingleOrDefaultAsync(m => m.Id == membershipId && m.CommunityId == communityId, ct)
            ?? throw AppException.NotFound(ErrorCodes.RequestNotFound, "This join request was not found.");
        if (target.Status != MembershipStatus.Pending)
        {
            throw AppException.Conflict(ErrorCodes.RequestAlreadyDecided, "This request has already been handled by another administrator.");
        }

        target.Status = approve ? MembershipStatus.Approved : MembershipStatus.Rejected;
        target.Role = MembershipRole.Member;
        target.DecidedAt = DateTime.UtcNow;
        target.DecidedByUserId = actorId;
        target.StatusReason = approve ? null : reason;
        db.Audit(communityId, actorId, approve ? AuditActions.JoinApproved : AuditActions.JoinRejected, targetUserId: target.UserId,
            metadata: reason is null ? null : new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var kind = approve ? "APPROVED" : "REJECTED";
        await realtime.PublishAsync([
            new CommunityBroadcast(communityId, MembershipEvent(communityId, membershipId, kind)),
            new UserMessage(target.UserId, MembershipEvent(communityId, membershipId, kind)),
        ]);
        return target.Status;
    }

    // ---------- Directory ----------

    private static async Task<IResult> ListMembers(Guid communityId, string? status, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var viewerId = http.User.UserId();
        var viewer = await gate.RequireAsync(communityId, viewerId, Requirement.Member, ct);
        var isAdmin = viewer.Role.IsAdmin();

        var wanted = MembershipStatus.Approved;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!EnumText<MembershipStatus>.TryParse(status, out wanted) || wanted is MembershipStatus.Pending)
            {
                throw AppException.BadRequest("INVALID_STATUS", "Unknown membership status filter.");
            }
            if (wanted != MembershipStatus.Approved && !isAdmin)
            {
                throw AppException.Forbidden(ErrorCodes.AdminRequired, "Only administrators can view former or banned members.");
            }
        }

        var rows = await db.Memberships.AsNoTracking()
            .Where(m => m.CommunityId == communityId && m.Status == wanted)
            .Select(m => new
            {
                m.Id, m.UserId, m.Role, m.Status, m.RequestedAt, m.DecidedAt, m.StatusReason,
                m.User.FullName, m.User.VehicleName, m.User.VehicleType, m.User.Email, m.User.Phone, m.User.LicensePlate,
            })
            .ToListAsync(ct);

        var active = await db.Occupancies.AsNoTracking()
            .Where(o => o.CommunityId == communityId && o.CheckedOutAt == null)
            .Select(o => new { o.UserId, o.ParkingSlotId, o.Slot.Name, o.CheckedInAt })
            .ToDictionaryAsync(o => o.UserId, ct);

        var members = rows
            .OrderByDescending(r => r.Role.Rank())
            .ThenBy(r => r.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(r =>
            {
                var isMe = r.UserId == viewerId;
                if (!isAdmin && !isMe)
                {
                    return new MemberDto(r.Id, r.UserId, r.FullName, r.VehicleName, r.Role, false, VehicleType: r.VehicleType);
                }
                var slot = active.TryGetValue(r.UserId, out var o) ? new ActiveSlotDto(o.ParkingSlotId, o.Name, o.CheckedInAt) : null;
                return new MemberDto(r.Id, r.UserId, r.FullName, r.VehicleName, r.Role, isMe,
                    r.Email, r.Phone, r.LicensePlate, r.Status, r.DecidedAt ?? r.RequestedAt, r.RequestedAt, isAdmin ? r.StatusReason : null, slot, r.VehicleType);
            })
            .ToList();

        return Results.Ok(new { members, viewerRole = viewer.Role });
    }

    // ---------- Removal, bans, roles ----------

    private static Task<IResult> Remove(Guid communityId, Guid membershipId, ReasonRequest? body, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        RemoveOrBan(communityId, membershipId, ban: false, body?.Reason, http, db, gate, realtime, ct);

    private static Task<IResult> Ban(Guid communityId, Guid membershipId, ReasonRequest? body, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct) =>
        RemoveOrBan(communityId, membershipId, ban: true, body?.Reason, http, db, gate, realtime, ct);

    /// <summary>
    /// Removes or bans a member. If the member is parked, the spot is released in the same transaction
    /// (checkout type MEMBER_REMOVAL), then their live connections lose access to the community.
    /// </summary>
    private static async Task<IResult> RemoveOrBan(Guid communityId, Guid membershipId, bool ban, string? reason, HttpContext http, AppDbContext db,
        CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        reason = ValidReason(reason);
        var actorId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, actor) = await gate.LockAndRequireAsync(communityId, actorId, Requirement.Admin, ct);
        var target = await db.Memberships.SingleOrDefaultAsync(m => m.Id == membershipId && m.CommunityId == communityId, ct)
            ?? throw AppException.NotFound(ErrorCodes.MemberNotFound, "Member not found.");

        if (target.UserId == actorId) throw AppException.Conflict(ErrorCodes.CannotActOnSelf, "You cannot remove or ban yourself. Use Leave community instead.");
        if (target.Role == MembershipRole.Owner && target.Status == MembershipStatus.Approved)
            throw AppException.Forbidden(ErrorCodes.OwnerProtected, "The owner cannot be removed or banned.");
        if (!ban && target.Status != MembershipStatus.Approved)
            throw AppException.Conflict(ErrorCodes.MemberNotFound, "Only approved members can be removed.");
        if (ban && target.Status == MembershipStatus.Banned)
            throw AppException.Conflict("ALREADY_BANNED", "This user is already banned.");

        var wasApproved = target.Status == MembershipStatus.Approved;
        var released = wasApproved ? await ReleaseActiveOccupancy(db, community, target.UserId, actorId, ct) : null;

        target.Status = ban ? MembershipStatus.Banned : MembershipStatus.Removed;
        target.Role = MembershipRole.Member;
        target.StatusReason = reason;
        target.DecidedAt = DateTime.UtcNow;
        target.DecidedByUserId = actorId;
        db.Audit(communityId, actorId, ban ? AuditActions.MemberBanned : AuditActions.MemberRemoved, targetUserId: target.UserId,
            targetSlotId: released?.ParkingSlotId, targetOccupancyId: released?.Id,
            metadata: new { reason, releasedSlot = released?.SlotNameSnapshot, actorRole = actor.Role });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var commands = new List<RealtimeCommand>();
        if (released is not null)
        {
            commands.Add(new CommunityBroadcast(communityId, new RealtimeEvent
            {
                Type = RealtimeEventTypes.SlotReleased, CommunityId = communityId, SlotId = released.ParkingSlotId,
                MapVersion = community.MapVersion, Data = new { status = SlotStatus.Available },
            }));
        }
        commands.Add(new CommunityBroadcast(communityId, MembershipEvent(communityId, membershipId, ban ? "BANNED" : "REMOVED")));
        if (wasApproved) commands.Add(new RevokeCommunityAccess(communityId, target.UserId, ban ? "BANNED" : "REMOVED"));
        await realtime.PublishAsync(commands);

        return Results.Ok(new { membershipId, status = target.Status, releasedSlotId = released?.ParkingSlotId });
    }

    private static async Task<IResult> Unban(Guid communityId, Guid membershipId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var actorId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await gate.LockAndRequireAsync(communityId, actorId, Requirement.Admin, ct);
        var target = await db.Memberships.SingleOrDefaultAsync(m => m.Id == membershipId && m.CommunityId == communityId && m.Status == MembershipStatus.Banned, ct)
            ?? throw AppException.NotFound(ErrorCodes.MemberNotFound, "Banned member not found.");
        // Unbanning lifts the block; the person may request to join again.
        target.Status = MembershipStatus.Removed;
        target.StatusReason = "Unbanned";
        target.DecidedAt = DateTime.UtcNow;
        target.DecidedByUserId = actorId;
        db.Audit(communityId, actorId, AuditActions.MemberUnbanned, targetUserId: target.UserId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await realtime.PublishAsync(new CommunityBroadcast(communityId, MembershipEvent(communityId, membershipId, "UNBANNED")));
        return Results.Ok(new { membershipId, status = target.Status });
    }

    private static async Task<IResult> ChangeRole(Guid communityId, Guid membershipId, ChangeRoleRequest body, HttpContext http, AppDbContext db,
        CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        if (!EnumText<MembershipRole>.TryParse(body.Role, out var role) || role == MembershipRole.Owner)
        {
            throw AppException.Validation(new Dictionary<string, string[]> { ["role"] = ["Role must be ADMIN or MEMBER. Use ownership transfer to change the owner."] });
        }
        var actorId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await gate.LockAndRequireAsync(communityId, actorId, Requirement.Admin, ct);
        var target = await db.Memberships.SingleOrDefaultAsync(m => m.Id == membershipId && m.CommunityId == communityId && m.Status == MembershipStatus.Approved, ct)
            ?? throw AppException.NotFound(ErrorCodes.MemberNotFound, "Member not found.");
        if (target.UserId == actorId) throw AppException.Conflict(ErrorCodes.CannotActOnSelf, "You cannot change your own role.");
        if (target.Role == MembershipRole.Owner) throw AppException.Forbidden(ErrorCodes.OwnerProtected, "The owner's role cannot be changed. Transfer ownership instead.");
        if (target.Role == role) return Results.Ok(new { membershipId, role });

        var previous = target.Role;
        target.Role = role;
        db.Audit(communityId, actorId, AuditActions.RoleChanged, targetUserId: target.UserId, metadata: new { from = previous, to = role });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync([
            new CommunityBroadcast(communityId, MembershipEvent(communityId, membershipId, "ROLE_CHANGED")),
            new UserMessage(target.UserId, MembershipEvent(communityId, membershipId, "ROLE_CHANGED")),
        ]);
        return Results.Ok(new { membershipId, role });
    }

    /// <summary>
    /// Atomic ownership transfer. The old owner is demoted to ADMIN before the new owner is promoted
    /// (two ordered statements), so the one-owner unique index is never violated mid-transaction.
    /// </summary>
    private static async Task<IResult> TransferOwnership(Guid communityId, TransferOwnershipRequest body, HttpContext http, AppDbContext db,
        CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var actorId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, owner) = await gate.LockAndRequireAsync(communityId, actorId, Requirement.Owner, ct);
        var target = await db.Memberships.SingleOrDefaultAsync(m => m.Id == body.MembershipId && m.CommunityId == communityId && m.Status == MembershipStatus.Approved, ct)
            ?? throw AppException.NotFound(ErrorCodes.MemberNotFound, "The new owner must be an approved member of this community.");
        if (target.UserId == actorId) throw AppException.Conflict(ErrorCodes.CannotActOnSelf, "You already own this community.");

        owner.Role = MembershipRole.Admin;
        await db.SaveChangesAsync(ct);
        target.Role = MembershipRole.Owner;
        community.OwnerUserId = target.UserId;
        db.Audit(communityId, actorId, AuditActions.OwnershipTransferred, targetUserId: target.UserId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync([
            new CommunityBroadcast(communityId, MembershipEvent(communityId, target.Id, "OWNERSHIP_TRANSFERRED")),
            new UserMessage(target.UserId, MembershipEvent(communityId, target.Id, "OWNERSHIP_TRANSFERRED")),
        ]);
        return Results.Ok(new { ownerUserId = target.UserId, ownerMembershipId = target.Id });
    }

    private static async Task<IResult> Leave(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (_, me) = await gate.LockAndRequireAsync(communityId, userId, Requirement.Member, ct);
        if (me.Role == MembershipRole.Owner)
        {
            throw AppException.Conflict(ErrorCodes.LastOwnerCannotLeave, "Transfer ownership to another member before leaving.");
        }
        if (await db.Occupancies.AnyAsync(o => o.CommunityId == communityId && o.UserId == userId && o.CheckedOutAt == null, ct))
        {
            throw AppException.Conflict(ErrorCodes.ActiveOccupancyExists, "You are still parked here. Check out before leaving the community.");
        }
        me.Status = MembershipStatus.Left;
        me.Role = MembershipRole.Member;
        me.DecidedAt = DateTime.UtcNow;
        me.StatusReason = null;
        db.Audit(communityId, userId, AuditActions.MemberLeft, targetUserId: userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync([
            new CommunityBroadcast(communityId, MembershipEvent(communityId, me.Id, "LEFT")),
            new RevokeCommunityAccess(communityId, userId, "LEFT"),
        ]);
        return Results.NoContent();
    }

    // ---------- helpers ----------

    /// <summary>Closes the user's active occupancy in a locked community and frees the slot. Bumps the map version.</summary>
    internal static async Task<Occupancy?> ReleaseActiveOccupancy(AppDbContext db, Community lockedCommunity, Guid userId, Guid actorId, CancellationToken ct)
    {
        var occupancy = await db.Occupancies.SingleOrDefaultAsync(o => o.CommunityId == lockedCommunity.Id && o.UserId == userId && o.CheckedOutAt == null, ct);
        if (occupancy is null) return null;
        var slot = await db.ParkingSlots.SingleAsync(s => s.Id == occupancy.ParkingSlotId, ct);
        occupancy.CheckedOutAt = DateTime.UtcNow;
        occupancy.CheckedOutByUserId = actorId;
        occupancy.CheckoutType = CheckoutType.MemberRemoval;
        slot.Status = SlotStatus.Available;
        slot.OccupiedByUserId = null;
        slot.ActiveOccupancyId = null;
        lockedCommunity.MapVersion++;
        return occupancy;
    }

    private static RealtimeEvent MembershipEvent(Guid communityId, Guid membershipId, string kind) => new()
    {
        Type = RealtimeEventTypes.MembershipUpdated,
        CommunityId = communityId,
        Data = new { membershipId, kind },
    };

    private static string? ValidReason(string? reason)
    {
        var normalized = Normalize.Text(reason);
        new FieldValidator().Check((normalized?.Length ?? 0) <= 300, "reason", "Reason must be at most 300 characters.").ThrowIfInvalid();
        return normalized;
    }
}
