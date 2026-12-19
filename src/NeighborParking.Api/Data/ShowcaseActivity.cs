using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeighborParking.Api.Common;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Memberships;
using NeighborParking.Api.Features.Parking;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Infrastructure;
using NeighborParking.Api.Realtime;

namespace NeighborParking.Api.Data;

/// <summary>
/// Keeps the sample communities alive while someone is looking at them: sample residents check in and out
/// now and then, and the sample admins approve join requests after a short wait. It uses the same
/// check-in, check-out and approval code as real users, so locks, audit entries and live updates all apply.
/// It never touches real people's parking, and it does nothing when nobody is connected (so a sleeping
/// database stays asleep).
/// </summary>
public sealed class ShowcaseActivity(IServiceScopeFactory scopes, ConnectionRegistry connections, IOptions<DatabaseOptions> options,
    ILogger<ShowcaseActivity> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ApproveAfter = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SeedShowcase) return;
        var rng = new Random();
        using var timer = new PeriodicTimer(Tick);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (connections.Count == 0) continue;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var gate = scope.ServiceProvider.GetRequiredService<CommunityGate>();
                var realtime = scope.ServiceProvider.GetRequiredService<RealtimePublisher>();

                await ApprovePendingAsync(db, gate, realtime, stoppingToken);

                var watched = connections.WatchedCommunities();
                if (watched.Count > 0)
                {
                    await MoveACarAsync(db, gate, realtime, watched, rng, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Sample activity is cosmetic: log and try again on the next tick.
                logger.LogWarning(ex, "Sample community activity skipped a tick.");
            }
        }
    }

    /// <summary>A visitor asked to join an approval-only sample community: its owner says yes after a short wait.</summary>
    private static async Task ApprovePendingAsync(AppDbContext db, CommunityGate gate, RealtimePublisher realtime, CancellationToken ct)
    {
        var due = DateTime.UtcNow - ApproveAfter;
        var pending = await db.Memberships.AsNoTracking()
            .Where(m => m.Status == MembershipStatus.Pending && m.RequestedAt < due && m.Community.IsSample && m.Community.Status == CommunityStatus.Active)
            .Select(m => new { m.Id, m.CommunityId, m.Community.OwnerUserId })
            .Take(5)
            .ToListAsync(ct);
        foreach (var p in pending)
        {
            db.ChangeTracker.Clear();
            try
            {
                await MembershipEndpoints.DecideCore(p.CommunityId, p.Id, approve: true, reason: null, p.OwnerUserId, db, gate, realtime, ct);
            }
            catch (AppException)
            {
                // Withdrawn or already decided in the meantime.
            }
        }
    }

    /// <summary>In one watched sample community, a sample resident either arrives or leaves, keeping the lot between ~30% and ~75% full.</summary>
    private static async Task MoveACarAsync(AppDbContext db, CommunityGate gate, RealtimePublisher realtime, HashSet<Guid> watched, Random rng,
        CancellationToken ct)
    {
        var candidates = await db.Communities.AsNoTracking()
            .Where(c => c.IsSample && c.Status == CommunityStatus.Active && watched.Contains(c.Id))
            .Select(c => new { c.Id, c.OwnerUserId })
            .ToListAsync(ct);
        if (candidates.Count == 0) return;
        var community = candidates[rng.Next(candidates.Count)];

        var slots = await db.ParkingSlots.AsNoTracking()
            .Where(s => s.CommunityId == community.Id && s.ArchivedAt == null)
            .Select(s => new { s.Id, s.Status, s.OccupiedByUserId, SampleOccupant = s.OccupiedBy != null && s.OccupiedBy.Email.EndsWith(ShowcaseSeeder.ResidentEmailDomain) })
            .ToListAsync(ct);
        if (slots.Count == 0) return;
        var fill = slots.Count(s => s.Status == SlotStatus.Occupied) / (double)slots.Count;
        var leave = fill > 0.75 || (fill > 0.3 && rng.NextDouble() < 0.5);

        db.ChangeTracker.Clear();
        try
        {
            if (leave)
            {
                var parked = slots.Where(s => s.Status == SlotStatus.Occupied && s.SampleOccupant).ToList();
                if (parked.Count == 0) return;
                var slot = parked[rng.Next(parked.Count)];
                await ParkingEndpoints.DoCheckOut(community.Id, slot.Id, slot.OccupiedByUserId!.Value, force: false, db, gate, realtime, ct);
            }
            else
            {
                var free = slots.Where(s => s.Status == SlotStatus.Available).ToList();
                if (free.Count == 0) return;
                var parkedUsers = slots.Where(s => s.OccupiedByUserId != null).Select(s => s.OccupiedByUserId!.Value).ToHashSet();
                var idle = await db.Memberships.AsNoTracking()
                    .Where(m => m.CommunityId == community.Id && m.Status == MembershipStatus.Approved &&
                                m.User.Email.EndsWith(ShowcaseSeeder.ResidentEmailDomain))
                    .Select(m => m.UserId)
                    .ToListAsync(ct);
                idle.RemoveAll(parkedUsers.Contains);
                if (idle.Count == 0) return;
                var user = idle[rng.Next(idle.Count)];
                var spot = free[rng.Next(free.Count)];
                await ParkingEndpoints.DoCheckIn(community.Id, spot.Id, user, user, CheckInType.Self, db, gate, realtime, ct);
            }
        }
        catch (AppException)
        {
            // A real user took the spot or left first: that's fine, try again next tick.
        }
    }
}
