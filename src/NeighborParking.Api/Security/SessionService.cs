using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Domain;
using NeighborParking.Api.Infrastructure;

namespace NeighborParking.Api.Security;

public static class AuthConstants
{
    public const string Scheme = "NeighborParkingSession";
    public const string SessionCookie = "np_session";
    public const string CsrfCookie = "np_xsrf";
    public const string CsrfHeader = "X-XSRF-TOKEN";
    public const string SessionIdClaim = "np:sid";
}

/// <summary>
/// Server-side sessions. The browser holds an opaque random token in an HttpOnly cookie; the
/// database stores only its SHA-256 hash, so a database leak does not expose usable tokens.
/// Sessions slide forward while in use, can be rotated, and can be revoked individually or all at once.
/// </summary>
public sealed class SessionService(AppDbContext db, IOptions<AppOptions> options, TimeProvider clock)
{
    private readonly AppOptions _options = options.Value;

    public TimeSpan Lifetime => TimeSpan.FromDays(_options.SessionLifetimeDays);

    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public async Task<Session> StartAsync(HttpContext http, Guid userId, CancellationToken ct)
    {
        var token = NewToken();
        var now = clock.GetUtcNow().UtcDateTime;
        var session = new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = HashToken(token),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now.Add(Lifetime),
            UserAgent = Truncate(http.Request.Headers.UserAgent.ToString(), 256),
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        WriteCookie(http, token, session.ExpiresAt);
        RotateCsrfToken(http);
        return session;
    }

    /// <summary>Replaces the current session token with a fresh one (refresh-token rotation).</summary>
    public async Task<Session> RotateAsync(HttpContext http, Guid sessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.RevokedAt == null && s.ExpiresAt > now, ct)
            ?? throw AppException.Unauthorized(ErrorCodes.SessionExpired, "Your session has expired. Please sign in again.");
        var token = NewToken();
        session.TokenHash = HashToken(token);
        session.LastSeenAt = now;
        session.ExpiresAt = now.Add(Lifetime);
        await db.SaveChangesAsync(ct);
        WriteCookie(http, token, session.ExpiresAt);
        RotateCsrfToken(http);
        return session;
    }

    public async Task RevokeAsync(Guid sessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
    }

    /// <returns>The ids of the revoked sessions.</returns>
    public async Task<List<Guid>> RevokeAllAsync(Guid userId, Guid? exceptSessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var query = db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now);
        if (exceptSessionId is { } keep) query = query.Where(s => s.Id != keep);
        var ids = await query.Select(s => s.Id).ToListAsync(ct);
        if (ids.Count > 0)
        {
            await db.Sessions.Where(s => ids.Contains(s.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);
        }
        return ids;
    }

    public void ClearCookie(HttpContext http)
    {
        http.Response.Cookies.Delete(AuthConstants.SessionCookie, CookieOptions(http, DateTime.UnixEpoch));
        RotateCsrfToken(http);
    }

    public void WriteCookie(HttpContext http, string token, DateTime expiresAt) =>
        http.Response.Cookies.Append(AuthConstants.SessionCookie, token, CookieOptions(http, expiresAt));

    /// <summary>Issues a new double-submit CSRF token whenever the authentication state changes.</summary>
    public void RotateCsrfToken(HttpContext http) => CsrfProtection.IssueToken(http, _options.CookieSecure);

    private CookieOptions CookieOptions(HttpContext http, DateTime expiresAt) => new()
    {
        HttpOnly = true,
        Secure = _options.CookieSecure || http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = new DateTimeOffset(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc)),
        IsEssential = true,
    };

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw AppException.Unauthorized(ErrorCodes.AuthenticationRequired, "Please sign in.");

    public static Guid SessionId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(AuthConstants.SessionIdClaim), out var id)
            ? id
            : throw AppException.Unauthorized(ErrorCodes.AuthenticationRequired, "Please sign in.");
}
