using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Infrastructure;

namespace NeighborParking.Api.Security;

/// <summary>
/// Authenticates requests (HTTP and SignalR) from the session cookie against the sessions table.
/// Revoked or expired sessions fail immediately. Active sessions slide forward: their expiry is
/// extended (without changing the token) once they pass the halfway point of their lifetime.
/// </summary>
public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db,
    IOptions<AppOptions> appOptions,
    TimeProvider clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private static readonly TimeSpan LastSeenResolution = TimeSpan.FromMinutes(5);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(AuthConstants.SessionCookie, out var token) || string.IsNullOrWhiteSpace(token) || token.Length > 128)
        {
            return AuthenticateResult.NoResult();
        }

        var hash = SessionService.HashToken(token);
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.Sessions.AsNoTracking()
            .Where(s => s.TokenHash == hash && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => new { s.Id, s.UserId, s.ExpiresAt, s.LastSeenAt, s.User.FullName })
            .SingleOrDefaultAsync(Context.RequestAborted);

        if (row is null)
        {
            Context.Items["np:session-invalid"] = true;
            return AuthenticateResult.Fail("Session is invalid or expired.");
        }

        var lifetime = TimeSpan.FromDays(appOptions.Value.SessionLifetimeDays);
        if (now - row.LastSeenAt > LastSeenResolution)
        {
            var slide = row.ExpiresAt - now < lifetime / 2;
            var newExpiry = slide ? now.Add(lifetime) : row.ExpiresAt;
            await db.Sessions.Where(s => s.Id == row.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.ExpiresAt, newExpiry), Context.RequestAborted);
            if (slide && !Response.HasStarted)
            {
                Response.Cookies.Append(AuthConstants.SessionCookie, token, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = appOptions.Value.CookieSecure || Request.IsHttps,
                    SameSite = SameSiteMode.Strict,
                    Path = "/",
                    Expires = new DateTimeOffset(DateTime.SpecifyKind(newExpiry, DateTimeKind.Utc)),
                    IsEssential = true,
                });
            }
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, row.UserId.ToString()),
            new Claim(ClaimTypes.Name, row.FullName),
            new Claim(AuthConstants.SessionIdClaim, row.Id.ToString()),
        ], AuthConstants.Scheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AuthConstants.Scheme));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var expired = Context.Items.ContainsKey("np:session-invalid");
        await ProblemWriter.WriteAsync(Context, expired
            ? AppException.Unauthorized(ErrorCodes.SessionExpired, "Your session has expired. Please sign in again.")
            : AppException.Unauthorized(ErrorCodes.AuthenticationRequired, "Please sign in to continue."));
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ProblemWriter.WriteAsync(Context, AppException.Forbidden("FORBIDDEN", "You do not have access to this resource."));
}
