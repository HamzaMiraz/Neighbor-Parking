using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using NeighborParking.Api.Data;
using NeighborParking.Api.Features.Auth;
using NeighborParking.Api.Features.Communities;
using NeighborParking.Api.Features.Layout;
using NeighborParking.Api.Features.Memberships;
using NeighborParking.Api.Features.Parking;
using NeighborParking.Api.Features.Shared;
using NeighborParking.Api.Infrastructure;
using NeighborParking.Api.Realtime;
using NeighborParking.Api.Security;

// `dotnet NeighborParking.Api.dll healthcheck`: container HEALTHCHECK probe (the runtime image has no curl).
if (args is ["healthcheck", ..])
{
    var port = Environment.GetEnvironmentVariable("HEALTHCHECK_PORT") ?? "8080";
    try
    {
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        using var response = await probe.GetAsync(new Uri($"http://127.0.0.1:{port}/health/live"));
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);
var command = args.FirstOrDefault(a => a is "migrate" or "seed");

// ---------- Configuration (validated at startup: fail fast on missing settings) ----------
// Hosting platforms hand out a postgres:// URI in DATABASE_URL; an explicit ConnectionStrings__Default wins.
var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    connectionString = HostingConventions.PostgresUrlToConnectionString(builder.Configuration["DATABASE_URL"]);
}
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Missing configuration: ConnectionStrings__Default or DATABASE_URL (PostgreSQL). See .env.example.");
    return 1;
}

// The platform's public URL (APP_PUBLIC_URL, or Render's RENDER_EXTERNAL_URL) is an allowed origin.
if (HostingConventions.PublicOrigin(builder.Configuration.GetValue<string>) is { } publicOrigin
    && !builder.Configuration.GetSection($"{AppOptions.Section}:AllowedOrigins").GetChildren().Any(c => string.Equals(c.Value?.TrimEnd('/'), publicOrigin, StringComparison.OrdinalIgnoreCase)))
{
    var next = builder.Configuration.GetSection($"{AppOptions.Section}:AllowedOrigins").GetChildren().Count();
    builder.Configuration.AddInMemoryCollection([new($"{AppOptions.Section}:AllowedOrigins:{next}", publicOrigin)]);
}

builder.Services.AddOptions<AppOptions>().Bind(builder.Configuration.GetSection(AppOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<DatabaseOptions>().Bind(builder.Configuration.GetSection(DatabaseOptions.Section));
var appOptions = builder.Configuration.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
var rateLimits = builder.Configuration.GetSection(RateLimitOptions.Section).Get<RateLimitOptions>() ?? new RateLimitOptions();
if (builder.Environment.IsProduction() && !appOptions.CookieSecure)
{
    Console.Error.WriteLine("Refusing to start: App__CookieSecure must be true in Production (serve the app over HTTPS).");
    return 1;
}

builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
    builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.IncludeScopes = false; o.TimestampFormat = "HH:mm:ss "; });
else
    builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.UseUtcTimestamp = true; });

// ---------- Services ----------
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 256 * 1024; // layouts are the largest payloads (≈ 2,500 cells)
});

// Npgsql tries GSSAPI (Kerberos) encryption by default, which needs native libraries the slim
// container image does not ship. Turn it off unless the connection string opts in explicitly.
if (!connectionString.Contains("GSS", StringComparison.OrdinalIgnoreCase))
{
    connectionString = new Npgsql.NpgsqlConnectionStringBuilder(connectionString) { GssEncryptionMode = Npgsql.GssEncryptionMode.Disable }.ConnectionString;
}

builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(connectionString, npgsql => npgsql.CommandTimeout(15))
    .UseSnakeCaseNamingConvention());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<CommunityGate>();
builder.Services.AddScoped<DemoSeeder>();
builder.Services.AddScoped<ShowcaseSeeder>();
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddSingleton<RealtimePublisher>();
builder.Services.AddHostedService<RealtimeDispatcher>();
builder.Services.AddHostedService<SessionCleanupJob>();
builder.Services.AddHostedService<ShowcaseActivity>();

builder.Services.Configure<JsonOptions>(o => JsonDefaults.Configure(o.SerializerOptions));
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddAuthentication(AuthConstants.Scheme)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(AuthConstants.Scheme, null);
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder(AuthConstants.Scheme).RequireAuthenticatedUser().Build());

builder.Services.AddNeighborParkingRateLimits(rateLimits);

builder.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 4 * 1024;
    o.KeepAliveInterval = TimeSpan.FromSeconds(15);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(40);
    o.MaximumParallelInvocationsPerClient = 1;
    o.EnableDetailedErrors = builder.Environment.IsDevelopment();
}).AddJsonProtocol(o => JsonDefaults.Configure(o.PayloadSerializerOptions));

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
builder.Services.AddOpenApi();

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.ForwardLimit = 2;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var proxy in appOptions.KnownProxies)
    {
        if (IPAddress.TryParse(proxy, out var ip)) o.KnownProxies.Add(ip);
    }
    if (appOptions.KnownProxies.Length == 0)
    {
        // No explicit proxies: trust the private networks a container/reverse proxy uses.
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("127.0.0.0/8"));
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("::1/128"));
    }
});

var app = builder.Build();

// ---------- One-off commands: `dotnet run -- migrate` / `dotnet run -- seed` ----------
if (command is not null)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    Console.WriteLine("Applying database migrations…");
    await db.Database.MigrateAsync();
    if (command == "seed")
    {
        if (app.Environment.IsProduction() && !args.Contains("--allow-production"))
        {
            Console.Error.WriteLine("Demo data is for development. Pass --allow-production to seed a production database anyway.");
            return 1;
        }
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(CancellationToken.None);
    }
    Console.WriteLine("Done.");
    return 0;
}

var dbOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<DatabaseOptions>>().Value;
if (dbOptions.MigrateOnStartup || dbOptions.SeedDemoData || dbOptions.SeedShowcase)
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    if (dbOptions.SeedDemoData && !app.Environment.IsProduction())
    {
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(CancellationToken.None);
    }
    if (dbOptions.SeedShowcase)
    {
        await scope.ServiceProvider.GetRequiredService<ShowcaseSeeder>().SeedAsync(CancellationToken.None);
    }
}

// ---------- Middleware pipeline ----------
if (appOptions.TrustForwardedHeaders) app.UseForwardedHeaders();
app.UseMiddleware<RequestCorrelation>();
app.UseExceptionHandler();
app.UseMiddleware<SecurityHeaders>();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseMiddleware<CsrfProtection>();

// Angular output (main-ABCD1234.js, chunk-Xy12_ab3.js, styles-….css) is content-hashed and cached forever;
// everything else (index.html, favicon, theme-init.js) is revalidated on each load.
var clientFiles = new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl =
        HashedAsset().IsMatch(ctx.File.Name) ? "public, max-age=31536000, immutable" : "no-cache",
};
if (appOptions.ServeClient)
{
    app.UseDefaultFiles();
    app.UseStaticFiles(clientFiles);
}

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// ---------- Endpoints ----------
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();

var api = app.MapGroup("/api/v1");
api.MapAuthEndpoints();
api.MapCommunityEndpoints();
api.MapMembershipEndpoints();
api.MapLayoutEndpoints();
api.MapParkingEndpoints();
api.MapFallback(() => Results.Problem(statusCode: 404, title: "Not found", extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.NotFound }))
    .AllowAnonymous();

app.MapHub<ParkingHub>("/hubs/parking", o =>
{
    o.ApplicationMaxBufferSize = 4 * 1024;
    o.TransportMaxBufferSize = 64 * 1024;
});

if (appOptions.ServeClient)
{
    // Client-side routes (e.g. /communities/123/map) serve the Angular shell.
    app.MapFallbackToFile("index.html", clientFiles).AllowAnonymous();
}

await app.RunAsync();
return 0;

partial class Program
{
    [System.Text.RegularExpressions.GeneratedRegex(@"-[A-Za-z0-9_]{8,}\.(js|css)$")]
    private static partial System.Text.RegularExpressions.Regex HashedAsset();
}

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
