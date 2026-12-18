using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NeighborParking.Api.Common;
using NeighborParking.Api.Infrastructure;

namespace NeighborParking.Api.Security;

/// <summary>
/// Defence in depth for cookie-authenticated mutations:
/// 1. The session cookie is SameSite=Strict.
/// 2. Requests carrying an Origin header must come from an allowed origin (also enforced for realtime upgrades).
/// 3. Double-submit token: a readable np_xsrf cookie must be echoed in the X-XSRF-TOKEN header
///    on every unsafe /api request. Angular's HttpClient does this automatically.
/// </summary>
public sealed class CsrfProtection(RequestDelegate next, IOptions<AppOptions> options)
{
    private readonly HashSet<string> _allowedOrigins = new(
        options.Value.AllowedOrigins.Select(o => o.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext http)
    {
        var path = http.Request.Path;
        var isApi = path.StartsWithSegments("/api");
        var isHub = path.StartsWithSegments("/hubs");
        var unsafeMethod = !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !HttpMethods.IsOptions(http.Request.Method);

        if ((isApi && unsafeMethod) || isHub)
        {
            var origin = http.Request.Headers.Origin.ToString();
            if (!string.IsNullOrEmpty(origin) && !IsAllowedOrigin(http, origin))
            {
                await ProblemWriter.WriteAsync(http, AppException.Forbidden(ErrorCodes.OriginDenied, "Request origin is not allowed."));
                return;
            }
        }

        if (isApi && unsafeMethod)
        {
            var cookie = http.Request.Cookies[AuthConstants.CsrfCookie];
            var header = http.Request.Headers[AuthConstants.CsrfHeader].ToString();
            if (string.IsNullOrEmpty(cookie) || string.IsNullOrEmpty(header) || !FixedTimeEquals(cookie, header))
            {
                IssueToken(http, options.Value.CookieSecure);
                await ProblemWriter.WriteAsync(http, AppException.Forbidden(ErrorCodes.CsrfInvalid, "Your security token expired. Please try again."));
                return;
            }
        }

        if (!http.Request.Cookies.ContainsKey(AuthConstants.CsrfCookie))
        {
            IssueToken(http, options.Value.CookieSecure);
        }

        await next(http);
    }

    public static void IssueToken(HttpContext http, bool secure)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        http.Response.Cookies.Append(AuthConstants.CsrfCookie, token, new CookieOptions
        {
            HttpOnly = false, // must be readable by the SPA to echo it in a header
            Secure = secure || http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
        });
    }

    private bool IsAllowedOrigin(HttpContext http, string origin)
    {
        var normalized = origin.TrimEnd('/');
        if (_allowedOrigins.Contains(normalized)) return true;
        // Same-origin requests are always allowed (honours forwarded scheme/host when a proxy is trusted).
        var self = $"{http.Request.Scheme}://{http.Request.Host}";
        return string.Equals(normalized, self, StringComparison.OrdinalIgnoreCase);
    }

    private static bool FixedTimeEquals(string a, string b) =>
        a.Length == b.Length && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}

public sealed class SecurityHeaders(RequestDelegate next, IWebHostEnvironment env)
{
    private const string Csp =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";

    public Task InvokeAsync(HttpContext http)
    {
        var headers = http.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        // The OpenAPI document in development is plain JSON, so the strict policy is safe everywhere.
        if (!env.IsDevelopment() || !http.Request.Path.StartsWithSegments("/openapi"))
        {
            headers.ContentSecurityPolicy = Csp;
        }
        if (http.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
        }
        return next(http);
    }
}
