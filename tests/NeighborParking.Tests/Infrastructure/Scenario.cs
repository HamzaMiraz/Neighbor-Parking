using System.Net;
using System.Text.Json;

namespace NeighborParking.Tests.Infrastructure;

public sealed record TestUser(ApiClient Client, Guid Id, string Email, string FullName);

public sealed record TestCommunity(Guid Id, Dictionary<string, Guid> Slots, int LayoutVersion);

/// <summary>Builds realistic, isolated scenarios through the public HTTP API.</summary>
public sealed class Scenario(ApiFixture fixture)
{
    public const string Password = "Passw0rd!x";

    public ApiFixture Fixture => fixture;

    public async Task<TestUser> RegisterAsync(string name = "Test User", string vehicle = "Test Car", string plate = "TEST-123")
    {
        var client = fixture.NewClient();
        var email = $"u{Guid.NewGuid():N}@test.local";
        var r = await client.PostAsync("/api/v1/auth/register", new
        {
            fullName = name, email, password = Password, phone = "+1 555 000 1111", vehicleName = vehicle, licensePlate = plate,
        });
        Assert.True(r.Status == HttpStatusCode.Created, r.ToString());
        return new TestUser(client, r["user"].GetProperty("id").GetGuid(), email, name);
    }

    public async Task<Guid> CreateCommunityAsync(TestUser owner, string? name = null, int rows = 5, int cols = 10, string? address = "12 Private Lane")
    {
        var r = await owner.Client.PostAsync("/api/v1/communities", new
        {
            name = name ?? "Community " + Guid.NewGuid().ToString("N")[..8], description = "Test community", address, gridRows = rows, gridCols = cols,
        });
        Assert.True(r.Status == HttpStatusCode.Created, r.ToString());
        return r["community"].GetProperty("id").GetGuid();
    }

    /// <summary>Creates a community whose first row holds parking spots S-01..S-nn and the second row is road.</summary>
    public async Task<TestCommunity> CommunityWithSlotsAsync(TestUser owner, int slotCount = 4)
    {
        var id = await CreateCommunityAsync(owner, cols: Math.Max(10, slotCount), rows: 5);
        var cells = new List<object>();
        for (var i = 0; i < slotCount; i++) cells.Add(new { row = 0, col = i, type = "PARKING", label = $"S-{i + 1:00}" });
        cells.Add(new { row = 1, col = 0, type = "ROAD", label = (string?)null });
        cells.Add(new { row = 1, col = 1, type = "ENTRY_GATE", label = "In" });
        var save = await owner.Client.PutAsync($"/api/v1/communities/{id}/layout", new { rows = 5, cols = Math.Max(10, slotCount), layoutVersion = 1, cells });
        Assert.True(save.Status == HttpStatusCode.OK, save.ToString());
        var map = await MapAsync(owner, id);
        return new TestCommunity(id, SlotIds(map), save["layoutVersion"].GetInt32());
    }

    /// <summary>Registers a user who requests to join and is approved by <paramref name="admin"/>. Returns the membership id.</summary>
    public async Task<(TestUser User, Guid MembershipId)> AddMemberAsync(TestUser admin, Guid communityId, string name = "Member", string vehicle = "Member Car", string plate = "MEM-001")
    {
        var user = await RegisterAsync(name, vehicle, plate);
        var membershipId = await JoinAndApproveAsync(admin, user, communityId);
        return (user, membershipId);
    }

    public async Task<Guid> JoinAndApproveAsync(TestUser admin, TestUser user, Guid communityId)
    {
        var join = await user.Client.PostAsync($"/api/v1/communities/{communityId}/join-requests");
        Assert.True(join.Status == HttpStatusCode.Created, join.ToString());
        var membershipId = join["membershipId"].GetGuid();
        var approve = await admin.Client.PostAsync($"/api/v1/communities/{communityId}/join-requests/{membershipId}/approve");
        Assert.True(approve.Status == HttpStatusCode.OK, approve.ToString());
        return membershipId;
    }

    public static async Task<JsonElement> MapAsync(TestUser user, Guid communityId)
    {
        var r = await user.Client.GetAsync($"/api/v1/communities/{communityId}/map");
        Assert.True(r.Status == HttpStatusCode.OK, r.ToString());
        return r.Body;
    }

    public static Dictionary<string, Guid> SlotIds(JsonElement map) =>
        map.GetProperty("cells").EnumerateArray()
            .Where(c => c.GetProperty("type").GetString() == "PARKING")
            .ToDictionary(c => c.GetProperty("label").GetString()!, c => c.GetProperty("slotId").GetGuid());

    public static JsonElement Cell(JsonElement map, string label) =>
        map.GetProperty("cells").EnumerateArray().Single(c => c.TryGetProperty("label", out var l) && l.GetString() == label);

    public static string SlotPath(Guid communityId, Guid slotId, string action) =>
        $"/api/v1/communities/{communityId}/slots/{slotId}/{action}";
}
