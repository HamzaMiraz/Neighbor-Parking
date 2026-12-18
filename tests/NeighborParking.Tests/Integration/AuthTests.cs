using System.Net;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class AuthTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    [Fact]
    public async Task Register_login_profile_logout_and_session_revocation()
    {
        var user = await _s.RegisterAsync("Alice Example", "Tesla Model 3", " ab-12 cd ");

        var me = await user.Client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, me.Status);
        var profile = me["user"];
        Assert.Equal(user.Email, profile.GetProperty("email").GetString());
        Assert.Equal("AB-12 CD", profile.GetProperty("licensePlate").GetString());
        Assert.Equal("+15550001111", profile.GetProperty("phone").GetString());
        Assert.False(profile.TryGetProperty("passwordHash", out _));
        Assert.DoesNotContain("argon2id", me.Raw, StringComparison.Ordinal);

        var update = await user.Client.PatchAsync("/api/v1/me", new { fullName = "Alice Updated", phone = "+15550002222", vehicleName = "Bike", licensePlate = "xy 9" });
        Assert.Equal(HttpStatusCode.OK, update.Status);
        Assert.Equal("XY 9", update["user"].GetProperty("licensePlate").GetString());

        var stolenCookie = user.Client.SessionCookie!;
        var logout = await user.Client.PostAsync("/api/v1/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.Status);
        Assert.Null(user.Client.SessionCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.Client.GetAsync("/api/v1/me")).Status);

        // The old token is revoked server-side, not merely forgotten by the browser.
        using var replay = fixture.NewClient();
        replay.SetCookie("np_session", stolenCookie);
        var replayed = await replay.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, replayed.Status);
        Assert.Equal("SESSION_EXPIRED", replayed.Code);

        using var again = fixture.NewClient();
        var login = await again.PostAsync("/api/v1/auth/login", new { email = user.Email.ToUpperInvariant(), password = Scenario.Password });
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("Alice Updated", login["user"].GetProperty("fullName").GetString());
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/api/v1/me")).Status);
    }

    [Fact]
    public async Task Session_endpoint_returns_200_for_anonymous_and_the_user_when_signed_in()
    {
        using var anon = fixture.NewClient();
        var anonymous = await anon.GetAsync("/api/v1/auth/session");
        Assert.Equal(HttpStatusCode.OK, anonymous.Status);
        Assert.True(!anonymous.Body.TryGetProperty("user", out var none) || none.ValueKind == System.Text.Json.JsonValueKind.Null);

        var user = await _s.RegisterAsync("Session Probe");
        var signedIn = await user.Client.GetAsync("/api/v1/auth/session");
        Assert.Equal(HttpStatusCode.OK, signedIn.Status);
        Assert.Equal(user.Email, signedIn["user"].GetProperty("email").GetString());

        // A revoked token is treated as anonymous here rather than failing.
        var cookie = user.Client.SessionCookie!;
        await user.Client.PostAsync("/api/v1/auth/logout");
        using var replay = fixture.NewClient();
        replay.SetCookie("np_session", cookie);
        var replayed = await replay.GetAsync("/api/v1/auth/session");
        Assert.Equal(HttpStatusCode.OK, replayed.Status);
        Assert.False(replayed.Body.TryGetProperty("user", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.Object);
    }

    [Fact]
    public async Task Login_failures_do_not_reveal_whether_the_account_exists()
    {
        var user = await _s.RegisterAsync();
        using var client = fixture.NewClient();
        var wrongPassword = await client.PostAsync("/api/v1/auth/login", new { email = user.Email, password = "WrongPass9" });
        var unknownEmail = await client.PostAsync("/api/v1/auth/login", new { email = "nobody-" + Guid.NewGuid() + "@test.local", password = "WrongPass9" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.Status);
        Assert.Equal("INVALID_CREDENTIALS", wrongPassword.Code);
        Assert.Equal(wrongPassword.Code, unknownEmail.Code);
        Assert.Equal(wrongPassword["detail"].GetString(), unknownEmail["detail"].GetString());
    }

    [Fact]
    public async Task Registration_validates_fields_and_rejects_duplicate_email()
    {
        var user = await _s.RegisterAsync();
        using var client = fixture.NewClient();
        var duplicate = await client.PostAsync("/api/v1/auth/register", new
        {
            fullName = "Copy Cat", email = user.Email.ToUpperInvariant(), password = "Passw0rd!x", phone = "5551234567", vehicleName = "Car", licensePlate = "AA-11",
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.Status);
        Assert.Equal("EMAIL_EXISTS", duplicate.Code);

        var invalid = await client.PostAsync("/api/v1/auth/register", new
        {
            fullName = "X", email = "not-an-email", password = "short", phone = "abc", vehicleName = "", licensePlate = "!",
        });
        Assert.Equal((HttpStatusCode)422, invalid.Status);
        Assert.Equal("VALIDATION_FAILED", invalid.Code);
        var errors = invalid["errors"];
        foreach (var field in new[] { "fullName", "email", "password", "phone", "vehicleName", "licensePlate" })
        {
            Assert.True(errors.TryGetProperty(field, out _), $"Expected a validation error for {field}: {invalid.Raw}");
        }

        // An oversized password is a validation error, never a server error.
        var huge = await client.PostAsync("/api/v1/auth/register", new
        {
            fullName = "Long Pass", email = $"long{Guid.NewGuid():N}@test.local", password = new string('a', 500) + "1", phone = "5551234567", vehicleName = "Car", licensePlate = "AA-11",
        });
        Assert.Equal((HttpStatusCode)422, huge.Status);
    }

    [Fact]
    public async Task Unsafe_requests_without_csrf_header_are_rejected()
    {
        var user = await _s.RegisterAsync();
        // A raw client sends the session cookie but no X-XSRF-TOKEN header.
        using var raw = fixture.Factory.CreateClient(new() { HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/communities")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { name = "Sneaky", gridRows = 2, gridCols = 2 }),
        };
        request.Headers.Add("Cookie", $"np_session={user.Client.SessionCookie}; np_xsrf=abc123");
        using var response = await raw.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("CSRF_TOKEN_INVALID", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // A foreign Origin is rejected even with a valid token.
        using var foreign = new HttpRequestMessage(HttpMethod.Post, "/api/v1/communities")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { name = "Sneaky", gridRows = 2, gridCols = 2 }),
        };
        foreign.Headers.Add("Cookie", $"np_session={user.Client.SessionCookie}; np_xsrf=abc123");
        foreign.Headers.Add("X-XSRF-TOKEN", "abc123");
        foreign.Headers.Add("Origin", "https://evil.example");
        using var foreignResponse = await raw.SendAsync(foreign);
        Assert.Equal(HttpStatusCode.Forbidden, foreignResponse.StatusCode);
        Assert.Contains("ORIGIN_DENIED", await foreignResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Protected_endpoints_require_authentication()
    {
        using var anonymous = fixture.NewClient();
        var r = await anonymous.GetAsync("/api/v1/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
        Assert.Equal("AUTHENTICATION_REQUIRED", r.Code);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_invalidates_the_old_one()
    {
        var user = await _s.RegisterAsync();
        var before = user.Client.SessionCookie!;
        var refresh = await user.Client.PostAsync("/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refresh.Status);
        Assert.NotEqual(before, user.Client.SessionCookie);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/v1/me")).Status);

        using var old = fixture.NewClient();
        old.SetCookie("np_session", before);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/v1/me")).Status);
    }

    [Fact]
    public async Task Password_change_requires_current_password_and_signs_out_other_sessions()
    {
        var user = await _s.RegisterAsync();
        using var otherDevice = fixture.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.PostAsync("/api/v1/auth/login", new { email = user.Email, password = Scenario.Password })).Status);

        var wrong = await user.Client.PostAsync("/api/v1/me/password", new { currentPassword = "nope", newPassword = "NewPassw0rd" });
        Assert.Equal((HttpStatusCode)422, wrong.Status);

        var ok = await user.Client.PostAsync("/api/v1/me/password", new { currentPassword = Scenario.Password, newPassword = "NewPassw0rd", signOutOtherSessions = true });
        Assert.Equal(HttpStatusCode.NoContent, ok.Status);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/v1/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/v1/me")).Status);

        using var fresh = fixture.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostAsync("/api/v1/auth/login", new { email = user.Email, password = "NewPassw0rd" })).Status);
    }
}
