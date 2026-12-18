using NeighborParking.Api.Infrastructure;
using Npgsql;

namespace NeighborParking.Tests.Unit;

public sealed class HostingConventionsTests
{
    [Fact]
    public void Neon_style_url_becomes_an_npgsql_connection_string()
    {
        var cs = HostingConventions.PostgresUrlToConnectionString(
            "postgresql://neondb_owner:p%40ss:w0rd@ep-cool-1234.eu-central-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require");

        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.Equal("ep-cool-1234.eu-central-1.aws.neon.tech", b.Host);
        Assert.Equal(5432, b.Port);
        Assert.Equal("neondb", b.Database);
        Assert.Equal("neondb_owner", b.Username);
        Assert.Equal("p@ss:w0rd", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
        Assert.Equal(ChannelBinding.Require, b.ChannelBinding);
    }

    [Fact]
    public void Port_and_disabled_ssl_are_kept()
    {
        var b = new NpgsqlConnectionStringBuilder(
            HostingConventions.PostgresUrlToConnectionString("postgres://u:p@db.internal:6543/app?sslmode=disable"));
        Assert.Equal(6543, b.Port);
        Assert.Equal(SslMode.Disable, b.SslMode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Host=localhost;Database=x")]
    [InlineData("mysql://u:p@h/db")]
    public void Non_postgres_values_are_ignored(string? value) =>
        Assert.Null(HostingConventions.PostgresUrlToConnectionString(value));

    [Fact]
    public void Public_origin_prefers_app_public_url_and_strips_paths()
    {
        var env = new Dictionary<string, string?>
        {
            ["APP_PUBLIC_URL"] = "https://parking.example.com/some/path/",
            ["RENDER_EXTERNAL_URL"] = "https://neighborparking.onrender.com",
        };
        Assert.Equal("https://parking.example.com", HostingConventions.PublicOrigin(k => env.GetValueOrDefault(k)));
        env.Remove("APP_PUBLIC_URL");
        Assert.Equal("https://neighborparking.onrender.com", HostingConventions.PublicOrigin(k => env.GetValueOrDefault(k)));
        Assert.Null(HostingConventions.PublicOrigin(_ => null));
    }
}
