using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NeighborParking.Api.Common;

namespace NeighborParking.Api.Infrastructure;

public static class RateLimitPolicies
{
    public const string Auth = "auth";
    public const string Search = "search";

    public static IServiceCollection AddNeighborParkingRateLimits(this IServiceCollection services, RateLimitOptions limits)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                await ProblemWriter.WriteAsync(context.HttpContext,
                    new AppException(429, ErrorCodes.RateLimited, "Too many requests. Please wait a moment and try again."));
            };

            // Registration, login and refresh: per client IP (the real IP when a trusted proxy forwards it).
            options.AddPolicy(Auth, http => RateLimitPartition.GetFixedWindowLimiter(
                "auth:" + ClientKey(http, preferUser: false),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limits.AuthPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

            // Discovery is abuse-sensitive (community enumeration), limited per user.
            options.AddPolicy(Search, http => RateLimitPartition.GetSlidingWindowLimiter(
                "search:" + ClientKey(http, preferUser: true),
                _ => new SlidingWindowRateLimiterOptions { PermitLimit = limits.SearchPerMinute, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0 }));

            // A generous global ceiling for every API call.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Path.StartsWithSegments("/api")
                    ? RateLimitPartition.GetTokenBucketLimiter("api:" + ClientKey(http, preferUser: true), _ => new TokenBucketRateLimiterOptions
                    {
                        TokenLimit = limits.GeneralPerMinute,
                        TokensPerPeriod = Math.Max(1, limits.GeneralPerMinute / 6),
                        ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                        QueueLimit = 0,
                    })
                    : RateLimitPartition.GetNoLimiter("static"));
        });
        return services;
    }

    private static string ClientKey(HttpContext http, bool preferUser)
    {
        if (preferUser && http.User.Identity?.IsAuthenticated == true)
        {
            return "u:" + http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        }
        return "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }
}
