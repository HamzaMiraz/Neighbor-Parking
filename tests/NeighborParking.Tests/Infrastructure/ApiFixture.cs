using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(NeighborParking.Tests.Infrastructure.ApiFixture))]

namespace NeighborParking.Tests.Infrastructure;

/// <summary>
/// One PostgreSQL container and one in-memory API host shared by every integration test.
/// Tests isolate themselves by registering fresh users and communities.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("neighborparking_tests")
        .WithUsername("np")
        .WithPassword("np_test_password")
        .Build();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();

        // Program.cs reads these before builder.Build(), so they must be real environment
        // variables (WebApplicationFactory configuration callbacks are applied too late).
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings__Default"] = _database.GetConnectionString() + ";Maximum Pool Size=200",
            ["RateLimits__AuthPerMinute"] = "100000",
            ["RateLimits__SearchPerMinute"] = "100000",
            ["RateLimits__GeneralPerMinute"] = "100000",
            ["App__ServeClient"] = "false",
            ["App__CookieSecure"] = "false",
            ["Database__MigrateOnStartup"] = "true",
            ["Database__SeedDemoData"] = "false",
            ["Logging__LogLevel__Default"] = "Warning",
            ["Logging__LogLevel__Microsoft.EntityFrameworkCore"] = "Error",
        };
        foreach (var (key, value) in settings) Environment.SetEnvironmentVariable(key, value);

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
        _ = Factory.Server; // start the host (applies migrations)
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    public ApiClient NewClient() => new(Factory);
}
