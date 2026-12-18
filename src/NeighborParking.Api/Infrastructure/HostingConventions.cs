using Npgsql;

namespace NeighborParking.Api.Infrastructure;

/// <summary>
/// Conventions used by hosting platforms (Render, Railway, Fly, Heroku-style hosts, Neon, Supabase):
/// a <c>DATABASE_URL</c> in URI form and a platform-provided public URL.
/// </summary>
public static class HostingConventions
{
    /// <summary>
    /// Converts <c>postgres://user:pass@host:port/db?sslmode=require&amp;channel_binding=require</c>
    /// into an Npgsql connection string. Returns null when <paramref name="url"/> is not a postgres URI.
    /// </summary>
    public static string? PostgresUrlToConnectionString(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("postgres" or "postgresql")) return null;

        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            // Serverless databases (e.g. Neon) suspend when idle and drop their connections:
            // keep pooled connections short-lived so a stale one is rarely handed out.
            ConnectionIdleLifetime = 60,
        };

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]).ToLowerInvariant();
            var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            switch (key)
            {
                case "sslmode":
                    builder.SslMode = value.ToLowerInvariant() switch
                    {
                        "disable" => SslMode.Disable,
                        "allow" => SslMode.Allow,
                        "prefer" => SslMode.Prefer,
                        "verify-ca" => SslMode.VerifyCA,
                        "verify-full" => SslMode.VerifyFull,
                        _ => SslMode.Require,
                    };
                    break;
                case "channel_binding":
                    builder.ChannelBinding = value.ToLowerInvariant() switch
                    {
                        "disable" => ChannelBinding.Disable,
                        "require" => ChannelBinding.Require,
                        _ => ChannelBinding.Prefer,
                    };
                    break;
                // Other libpq options (application_name, connect_timeout, …) are not needed here.
            }
        }

        return builder.ConnectionString;
    }

    /// <summary>The app's public origin as announced by the platform, if any (no trailing slash).</summary>
    public static string? PublicOrigin(Func<string, string?> env)
    {
        foreach (var name in new[] { "APP_PUBLIC_URL", "RENDER_EXTERNAL_URL" })
        {
            var value = env(name);
            if (!string.IsNullOrWhiteSpace(value) && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
            {
                return uri.GetLeftPart(UriPartial.Authority);
            }
        }
        return null;
    }
}
