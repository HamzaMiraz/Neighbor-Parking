using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;

namespace NeighborParking.Api.Features.Shared;

public enum Requirement { Member, Admin, Owner }

/// <summary>
/// Central authorization and locking for community-scoped work.
///
/// Concurrency design: every transaction that changes a community's memberships, layout or
/// occupancy first takes a row lock on the community (SELECT ... FOR UPDATE). This gives one
/// global lock order (community → memberships → slots → occupancies), so check-in, check-out,
/// member removal and layout edits can never deadlock, and all authorization checks are repeated
/// inside the transaction against locked state (no time-of-check/time-of-use gaps).
/// Partial unique indexes remain the final guard if application logic is ever wrong.
/// </summary>
public sealed class CommunityGate(AppDbContext db)
{
    /// <summary>Non-locking check for read endpoints. Non-members get 404 so private communities are not revealed.</summary>
    public async Task<Membership> RequireAsync(Guid communityId, Guid userId, Requirement requirement, CancellationToken ct)
    {
        var membership = await db.Memberships.AsNoTracking()
            .Where(m => m.CommunityId == communityId && m.UserId == userId)
            .Include(m => m.Community)
            .SingleOrDefaultAsync(ct);
        return Check(membership, requirement);
    }

    /// <summary>Locks the community row for the current transaction and returns the tracked entity.</summary>
    public async Task<Community> LockCommunityAsync(Guid communityId, CancellationToken ct)
    {
        var rows = await db.Communities
            .FromSql($"SELECT * FROM communities WHERE id = {communityId} FOR UPDATE")
            .ToListAsync(ct);
        var community = rows.SingleOrDefault();
        if (community is null || community.Status != CommunityStatus.Active)
        {
            throw NotFound();
        }
        return community;
    }

    /// <summary>Locks the community and verifies the actor's membership inside the transaction.</summary>
    public async Task<(Community Community, Membership Actor)> LockAndRequireAsync(Guid communityId, Guid userId, Requirement requirement, CancellationToken ct)
    {
        var community = await LockCommunityAsync(communityId, ct);
        var membership = await db.Memberships
            .SingleOrDefaultAsync(m => m.CommunityId == communityId && m.UserId == userId, ct);
        if (membership is not null) membership.Community = community;
        return (community, Check(membership, requirement));
    }

    private static Membership Check(Membership? membership, Requirement requirement)
    {
        if (membership is null || membership.Status != MembershipStatus.Approved || membership.Community.Status != CommunityStatus.Active)
        {
            throw NotFound();
        }
        if (requirement == Requirement.Admin && !membership.Role.IsAdmin())
        {
            throw AppException.Forbidden(ErrorCodes.AdminRequired, "Only community administrators can do this.");
        }
        if (requirement == Requirement.Owner && membership.Role != MembershipRole.Owner)
        {
            throw AppException.Forbidden(ErrorCodes.OwnerRequired, "Only the community owner can do this.");
        }
        return membership;
    }

    public static AppException NotFound() =>
        AppException.NotFound(ErrorCodes.CommunityNotFound, "This community does not exist or you do not have access to it.");
}

public static class AuditExtensions
{
    public static void Audit(this AppDbContext db, Guid? communityId, Guid actorUserId, string action,
        Guid? targetUserId = null, Guid? targetSlotId = null, Guid? targetOccupancyId = null, object? metadata = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.CreateVersion7(),
            CommunityId = communityId,
            ActorUserId = actorUserId,
            Action = action,
            TargetUserId = targetUserId,
            TargetSlotId = targetSlotId,
            TargetOccupancyId = targetOccupancyId,
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata, JsonDefaults.Options),
            CreatedAt = DateTime.UtcNow,
        });
    }
}
