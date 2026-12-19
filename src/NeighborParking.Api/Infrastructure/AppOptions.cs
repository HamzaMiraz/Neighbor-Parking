using System.ComponentModel.DataAnnotations;

namespace NeighborParking.Api.Infrastructure;

public sealed class AppOptions
{
    public const string Section = "App";

    /// <summary>Browser origins allowed to make state-changing requests and open realtime connections.</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>Must be true in production (HTTPS). Cookies are then marked Secure.</summary>
    public bool CookieSecure { get; set; }

    [Range(1, 90)]
    public int SessionLifetimeDays { get; set; } = 14;

    /// <summary>Honour X-Forwarded-For/Proto from a reverse proxy (nginx, Caddy, a cloud load balancer).</summary>
    public bool TrustForwardedHeaders { get; set; }

    /// <summary>Optional reverse-proxy IP addresses. Empty with TrustForwardedHeaders=true trusts any proxy (use only on private networks).</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Serve the built Angular app from wwwroot.</summary>
    public bool ServeClient { get; set; } = true;
}

public sealed class RateLimitOptions
{
    public const string Section = "RateLimits";

    [Range(1, 100_000)] public int AuthPerMinute { get; set; } = 10;
    [Range(1, 100_000)] public int SearchPerMinute { get; set; } = 40;
    [Range(1, 100_000)] public int GeneralPerMinute { get; set; } = 600;
}

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>Apply pending migrations when the web server starts. Recommended only for development.</summary>
    public bool MigrateOnStartup { get; set; }

    /// <summary>Create demo data on startup if the database is empty. Development only.</summary>
    public bool SeedDemoData { get; set; }

    /// <summary>
    /// Create about ten sample communities (open and approval-only, with parked cars) so new visitors
    /// have something to explore, and keep them lively while someone is watching. Safe in production.
    /// </summary>
    public bool SeedShowcase { get; set; }
}
