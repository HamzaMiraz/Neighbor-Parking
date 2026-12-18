using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Security;

namespace NeighborParking.Api.Realtime;

public interface IParkingClient
{
    Task Event(RealtimeEvent evt);
}

/// <summary>
/// Realtime endpoint (/hubs/parking). Every connection is authenticated by the session cookie.
/// A client must explicitly subscribe to a community; the subscription is authorized against an
/// approved membership and can be revoked server-side at any time.
/// </summary>
[Authorize]
public sealed class ParkingHub(ConnectionRegistry registry, AppDbContext db, ILogger<ParkingHub> logger) : Hub<IParkingClient>
{
    public static string CommunityGroup(Guid communityId) => $"c:{communityId:N}";
    public static string UserGroup(Guid userId) => $"u:{userId:N}";

    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        registry.Add(Context.ConnectionId, user.UserId(), user.SessionId(), Context);
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(user.UserId()));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Subscribes to a community's live map. Returns the current map version.</summary>
    public async Task<long> Subscribe(Guid communityId)
    {
        var userId = Context.User!.UserId();

        // Register before checking membership. A concurrent revocation either finds this
        // registration and removes it, or commits before the check below and is seen by it.
        registry.AddCommunity(Context.ConnectionId, communityId);
        await Groups.AddToGroupAsync(Context.ConnectionId, CommunityGroup(communityId));

        var version = await db.Memberships.AsNoTracking()
            .Where(m => m.CommunityId == communityId && m.UserId == userId && m.Status == MembershipStatus.Approved
                        && m.Community.Status == CommunityStatus.Active)
            .Select(m => (long?)m.Community.MapVersion)
            .SingleOrDefaultAsync(Context.ConnectionAborted);

        if (version is null)
        {
            registry.RemoveCommunity(Context.ConnectionId, communityId);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, CommunityGroup(communityId));
            logger.LogInformation("Realtime subscription denied for user {UserId} to community {CommunityId}", userId, communityId);
            throw new HubException("COMMUNITY_ACCESS_DENIED");
        }
        return version.Value;
    }

    public async Task Unsubscribe(Guid communityId)
    {
        registry.RemoveCommunity(Context.ConnectionId, communityId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, CommunityGroup(communityId));
    }
}
