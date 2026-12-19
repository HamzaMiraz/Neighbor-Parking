using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Infrastructure;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;
using Npgsql;

namespace NeighborParking.Api.Features.Communities;

public sealed record CreateCommunityRequest(string? Name, string? Description, string? Address, int GridRows, int GridCols, string? JoinPolicy = null);
public sealed record UpdateCommunityRequest(string? Name, string? Description, string? Address, string? JoinPolicy = null);
public sealed record ArchiveCommunityRequest(string? ConfirmName);

public sealed record CommunityDetailDto(
    Guid Id, string Name, string Code, string? Description, string? Address, MembershipRole Role,
    int GridRows, int GridCols, int LayoutVersion, long MapVersion, Guid OwnerUserId,
    int MemberCount, int TotalSpots, int AvailableSpots, int? PendingRequestCount, DateTime CreatedAt,
    JoinPolicy JoinPolicy, bool IsSample);

/// <summary>What outsiders may see: no address, layout, occupancy or member names.</summary>
public sealed record SearchResultDto(Guid Id, string Name, string Code, string? Description, MembershipStatus? MembershipStatus,
    JoinPolicy JoinPolicy, bool IsSample, int MemberCount, int TotalSpots);

public sealed record MyParkingDto(Guid CommunityId, string CommunityName, Guid SlotId, string SlotName, DateTime CheckedInAt);

public sealed record CommunityCardDto(
    Guid Id, string Name, string Code, string? Description, MembershipRole Role,
    int TotalSpots, int AvailableSpots, int? PendingRequestCount, MyParkingDto? MyParking, bool IsSample = false);

public sealed record MyRequestDto(Guid MembershipId, Guid CommunityId, string CommunityName, string CommunityCode, MembershipStatus Status, DateTime RequestedAt, string? Reason);

public static class CommunityEndpoints
{
    // Unambiguous alphabet (no 0/O, 1/I/L): 30^8 ≈ 6.5e11 codes, readable when shared aloud.
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ2345679";

    public static void MapCommunityEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/dashboard", Dashboard).WithTags("Dashboard");
        api.MapGet("/memberships/requests/mine", MyRequests).WithTags("Dashboard");

        var group = api.MapGroup("/communities").WithTags("Communities");
        group.MapGet("/search", Search).RequireRateLimiting(RateLimitPolicies.Search);
        group.MapGet("/discover", Discover).RequireRateLimiting(RateLimitPolicies.Search)
            .WithSummary("Up to 10 random active communities the caller has not joined yet, for browsing.");
        group.MapPost("", Create);
        group.MapGet("/{communityId:guid}", Get);
        group.MapPatch("/{communityId:guid}", Update);
        group.MapPost("/{communityId:guid}/archive", Archive);
    }

    public static string NewCode() =>
        string.Create(8, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        });

    private static async Task<IResult> Dashboard(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = http.User.UserId();
        var memberships = await db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Approved && m.Community.Status == CommunityStatus.Active)
            .Select(m => new { m.CommunityId, m.Role, m.Community.Name, m.Community.Code, m.Community.Description, m.Community.IsSample })
            .ToListAsync(ct);
        var ids = memberships.Select(m => m.CommunityId).ToList();

        var spots = await db.ParkingSlots.AsNoTracking()
            .Where(s => ids.Contains(s.CommunityId) && s.ArchivedAt == null)
            .GroupBy(s => s.CommunityId)
            .Select(g => new { CommunityId = g.Key, Total = g.Count(), Available = g.Count(s => s.Status == SlotStatus.Available) })
            .ToDictionaryAsync(x => x.CommunityId, ct);

        var adminIds = memberships.Where(m => m.Role.IsAdmin()).Select(m => m.CommunityId).ToList();
        var pending = await db.Memberships.AsNoTracking()
            .Where(m => adminIds.Contains(m.CommunityId) && m.Status == MembershipStatus.Pending)
            .GroupBy(m => m.CommunityId)
            .Select(g => new { CommunityId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CommunityId, x => x.Count, ct);

        var parking = await MyActiveParking(db, userId, ct);
        var parkingByCommunity = parking.ToDictionary(p => p.CommunityId);

        var cards = memberships
            .Select(m => new CommunityCardDto(
                m.CommunityId, m.Name, m.Code, m.Description, m.Role,
                spots.TryGetValue(m.CommunityId, out var s) ? s.Total : 0,
                spots.TryGetValue(m.CommunityId, out var s2) ? s2.Available : 0,
                m.Role.IsAdmin() ? pending.GetValueOrDefault(m.CommunityId) : null,
                parkingByCommunity.GetValueOrDefault(m.CommunityId), m.IsSample))
            .OrderByDescending(c => c.Role.Rank())
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var requests = await MyRequestList(db, userId, ct);
        return Results.Ok(new { communities = cards, pendingRequests = requests, activeParking = parking });
    }

    private static async Task<IResult> MyRequests(HttpContext http, AppDbContext db, CancellationToken ct) =>
        Results.Ok(new { requests = await MyRequestList(db, http.User.UserId(), ct) });

    private static Task<List<MyRequestDto>> MyRequestList(AppDbContext db, Guid userId, CancellationToken ct)
    {
        // Pending requests, plus rejections from the last 14 days so the user learns the outcome.
        var recent = DateTime.UtcNow.AddDays(-14);
        return db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.Community.Status == CommunityStatus.Active &&
                        (m.Status == MembershipStatus.Pending || (m.Status == MembershipStatus.Rejected && m.DecidedAt > recent)))
            .OrderByDescending(m => m.RequestedAt)
            .Select(m => new MyRequestDto(m.Id, m.CommunityId, m.Community.Name, m.Community.Code, m.Status, m.RequestedAt,
                m.Status == MembershipStatus.Rejected ? m.StatusReason : null))
            .ToListAsync(ct);
    }

    internal static Task<List<MyParkingDto>> MyActiveParking(AppDbContext db, Guid userId, CancellationToken ct) =>
        db.Occupancies.AsNoTracking()
            .Where(o => o.UserId == userId && o.CheckedOutAt == null)
            .Join(db.Communities.Where(c => c.Status == CommunityStatus.Active), o => o.CommunityId, c => c.Id,
                (o, c) => new MyParkingDto(c.Id, c.Name, o.ParkingSlotId, o.Slot.Name, o.CheckedInAt))
            .ToListAsync(ct);

    /// <summary>
    /// Discovery by partial name or exact code. Outsiders only ever see name, code, description and
    /// their own request status — never address, layout, occupancy or members.
    /// </summary>
    private static async Task<IResult> Search(string? q, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var query = Normalize.Text(q) ?? "";
        if (query.Length < 2 || query.Length > 100)
        {
            return Results.Ok(new { results = Array.Empty<SearchResultDto>() });
        }
        var userId = http.User.UserId();
        var code = Normalize.CommunityCode(query);
        var pattern = "%" + query.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";

        var results = await db.Communities.AsNoTracking()
            .Where(c => c.Status == CommunityStatus.Active && (c.Code == code || EF.Functions.ILike(c.Name, pattern, "\\")))
            .OrderByDescending(c => c.Code == code)
            .ThenBy(c => c.Name)
            .Take(20)
            .Select(ToSearchResult(db, userId))
            .ToListAsync(ct);
        return Results.Ok(new { results });
    }

    /// <summary>Random sample of communities to browse. Communities the caller already belongs to are left out.</summary>
    private static async Task<IResult> Discover(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var userId = http.User.UserId();
        var results = await db.Communities.AsNoTracking()
            .Where(c => c.Status == CommunityStatus.Active &&
                        !db.Memberships.Any(m => m.CommunityId == c.Id && m.UserId == userId &&
                                                 (m.Status == MembershipStatus.Approved || m.Status == MembershipStatus.Banned)))
            .OrderBy(_ => EF.Functions.Random())
            .Take(10)
            .Select(ToSearchResult(db, userId))
            .ToListAsync(ct);
        return Results.Ok(new { results });
    }

    private static System.Linq.Expressions.Expression<Func<Community, SearchResultDto>> ToSearchResult(AppDbContext db, Guid userId) =>
        c => new SearchResultDto(c.Id, c.Name, c.Code, c.Description,
            db.Memberships.Where(m => m.CommunityId == c.Id && m.UserId == userId).Select(m => (MembershipStatus?)m.Status).FirstOrDefault(),
            c.JoinPolicy, c.IsSample,
            db.Memberships.Count(m => m.CommunityId == c.Id && m.Status == MembershipStatus.Approved),
            db.ParkingSlots.Count(s => s.CommunityId == c.Id && s.ArchivedAt == null));

    private static bool TryJoinPolicy(string? text, out JoinPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(text)) { policy = JoinPolicy.Approval; return true; }
        return EnumText<JoinPolicy>.TryParse(text, out policy);
    }

    private static async Task<IResult> Create(CreateCommunityRequest body, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var name = Normalize.Text(body.Name);
        var description = Normalize.MultilineText(body.Description);
        var address = Normalize.Text(body.Address);
        new FieldValidator()
            .Length(name, "name", "Community name", 2, 100)
            .Check((description?.Length ?? 0) <= 500, "description", "Description must be at most 500 characters.")
            .Check((address?.Length ?? 0) <= 200, "address", "Address must be at most 200 characters.")
            .Check(body.GridRows is >= 1 and <= 50, "gridRows", "Rows must be between 1 and 50.")
            .Check(body.GridCols is >= 1 and <= 50, "gridCols", "Columns must be between 1 and 50.")
            .Check(TryJoinPolicy(body.JoinPolicy, out var joinPolicy), "joinPolicy", "Choose who can join.")
            .ThrowIfInvalid();

        var userId = http.User.UserId();
        for (var attempt = 0; ; attempt++)
        {
            var community = new Community
            {
                Id = Guid.CreateVersion7(),
                Name = name!,
                Code = NewCode(),
                Description = description,
                Address = address,
                OwnerUserId = userId,
                GridRows = body.GridRows,
                GridCols = body.GridCols,
                JoinPolicy = joinPolicy,
            };
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.Communities.Add(community);
            db.Memberships.Add(new Membership
            {
                Id = Guid.CreateVersion7(),
                CommunityId = community.Id,
                UserId = userId,
                Role = MembershipRole.Owner,
                Status = MembershipStatus.Approved,
                RequestedAt = DateTime.UtcNow,
                DecidedAt = DateTime.UtcNow,
                DecidedByUserId = userId,
            });
            db.Audit(community.Id, userId, AuditActions.CommunityCreated, metadata: new { community.Name, community.Code, body.GridRows, body.GridCols, joinPolicy });
            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Created($"/api/v1/communities/{community.Id}", new { community = await Detail(db, community.Id, userId, ct) });
            }
            catch (DbUpdateException ex) when (attempt < 3 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Extremely unlikely code collision: retry with a new code.
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
    }

    private static async Task<IResult> Get(Guid communityId, HttpContext http, AppDbContext db, CommunityGate gate, CancellationToken ct)
    {
        var userId = http.User.UserId();
        await gate.RequireAsync(communityId, userId, Requirement.Member, ct);
        return Results.Ok(new { community = await Detail(db, communityId, userId, ct) });
    }

    private static async Task<IResult> Update(Guid communityId, UpdateCommunityRequest body, HttpContext http, AppDbContext db, CommunityGate gate,
        RealtimePublisher realtime, CancellationToken ct)
    {
        var name = Normalize.Text(body.Name);
        var description = Normalize.MultilineText(body.Description);
        var address = Normalize.Text(body.Address);
        new FieldValidator()
            .Length(name, "name", "Community name", 2, 100)
            .Check((description?.Length ?? 0) <= 500, "description", "Description must be at most 500 characters.")
            .Check((address?.Length ?? 0) <= 200, "address", "Address must be at most 200 characters.")
            .Check(body.JoinPolicy is null || EnumText<JoinPolicy>.TryParse(body.JoinPolicy, out _), "joinPolicy", "Choose who can join.")
            .ThrowIfInvalid();

        var userId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, _) = await gate.LockAndRequireAsync(communityId, userId, Requirement.Admin, ct);
        var changes = new Dictionary<string, object?>();
        if (community.Name != name) { changes["name"] = name; community.Name = name!; }
        if (community.Description != description) { changes["description"] = true; community.Description = description; }
        if (community.Address != address) { changes["address"] = true; community.Address = address; }
        if (body.JoinPolicy is not null && EnumText<JoinPolicy>.TryParse(body.JoinPolicy, out var policy) && community.JoinPolicy != policy)
        {
            changes["joinPolicy"] = policy;
            community.JoinPolicy = policy;
        }
        if (changes.Count > 0)
        {
            db.Audit(communityId, userId, AuditActions.CommunityUpdated, metadata: changes);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        if (changes.Count > 0)
        {
            await realtime.PublishAsync(new CommunityBroadcast(communityId, new RealtimeEvent { Type = RealtimeEventTypes.CommunityUpdated, CommunityId = communityId }));
        }
        return Results.Ok(new { community = await Detail(db, communityId, userId, ct) });
    }

    /// <summary>Owner-only. Requires every spot to be free, then hides the community from everyone while keeping history.</summary>
    private static async Task<IResult> Archive(Guid communityId, ArchiveCommunityRequest body, HttpContext http, AppDbContext db, CommunityGate gate,
        RealtimePublisher realtime, CancellationToken ct)
    {
        var userId = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (community, _) = await gate.LockAndRequireAsync(communityId, userId, Requirement.Owner, ct);
        if (!string.Equals(Normalize.Text(body.ConfirmName), community.Name, StringComparison.Ordinal))
        {
            throw AppException.Validation(new Dictionary<string, string[]> { ["confirmName"] = ["Type the community name exactly to confirm."] });
        }
        if (await db.Occupancies.AnyAsync(o => o.CommunityId == communityId && o.CheckedOutAt == null, ct))
        {
            throw AppException.Conflict(ErrorCodes.ActiveOccupancyExists, "Some spots are still occupied. Release every spot before archiving.");
        }
        community.Status = CommunityStatus.Archived;
        community.ArchivedAt = DateTime.UtcNow;
        db.Audit(communityId, userId, AuditActions.CommunityArchived);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await realtime.PublishAsync(new CommunityBroadcast(communityId, new RealtimeEvent
        {
            Type = RealtimeEventTypes.CommunityUpdated,
            CommunityId = communityId,
            Data = new { status = CommunityStatus.Archived },
        }));
        return Results.NoContent();
    }

    internal static async Task<CommunityDetailDto> Detail(AppDbContext db, Guid communityId, Guid userId, CancellationToken ct)
    {
        var row = await db.Memberships.AsNoTracking()
            .Where(m => m.CommunityId == communityId && m.UserId == userId)
            .Select(m => new { m.Role, m.Community })
            .SingleAsync(ct);
        var c = row.Community;
        var memberCount = await db.Memberships.CountAsync(m => m.CommunityId == communityId && m.Status == MembershipStatus.Approved, ct);
        var total = await db.ParkingSlots.CountAsync(s => s.CommunityId == communityId && s.ArchivedAt == null, ct);
        var available = await db.ParkingSlots.CountAsync(s => s.CommunityId == communityId && s.ArchivedAt == null && s.Status == SlotStatus.Available, ct);
        int? pending = row.Role.IsAdmin()
            ? await db.Memberships.CountAsync(m => m.CommunityId == communityId && m.Status == MembershipStatus.Pending, ct)
            : null;
        return new CommunityDetailDto(c.Id, c.Name, c.Code, c.Description, c.Address, row.Role, c.GridRows, c.GridCols,
            c.LayoutVersion, c.MapVersion, c.OwnerUserId, memberCount, total, available, pending, c.CreatedAt, c.JoinPolicy, c.IsSample);
    }
}
