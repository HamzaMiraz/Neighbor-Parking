using System.Net;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class LayoutTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    private static object Parking(int row, int col, string label, Guid? slotId = null) => new { row, col, type = "PARKING", label, slotId };

    [Fact]
    public async Task Saving_increments_version_and_stale_versions_conflict()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        Assert.Equal(2, community.LayoutVersion);

        var save = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 6, cols = 10, layoutVersion = 2,
            cells = new object[] { Parking(0, 0, "S-01"), Parking(0, 1, "S-02"), Parking(5, 9, "Corner"), new { row = 3, col = 3, type = "PILLAR" } },
        });
        Assert.Equal(HttpStatusCode.OK, save.Status);
        Assert.Equal(3, save["layoutVersion"].GetInt32());
        Assert.Equal(1, save["summary"].GetProperty("added").GetInt32());

        var stale = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new { rows = 6, cols = 10, layoutVersion = 2, cells = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.Equal("LAYOUT_VERSION_CONFLICT", stale.Code);

        var map = await Scenario.MapAsync(owner, community.Id);
        Assert.Equal(6, map.GetProperty("rows").GetInt32());
        Assert.Equal(3, map.GetProperty("layoutVersion").GetInt32());
        Assert.Equal(community.Slots["S-01"], Scenario.Cell(map, "S-01").GetProperty("slotId").GetGuid()); // identity kept
        Assert.Equal("PILLAR", map.GetProperty("cells").EnumerateArray().Single(c => c.GetProperty("row").GetInt32() == 3).GetProperty("type").GetString());

        var layout = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/layout");
        Assert.Equal(3, layout["layoutVersion"].GetInt32());
    }

    [Fact]
    public async Task Only_admins_can_edit_and_invalid_layouts_are_rejected()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 1);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);

        Assert.Equal("ADMIN_REQUIRED", (await member.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new { rows = 2, cols = 2, layoutVersion = community.LayoutVersion, cells = Array.Empty<object>() })).Code);
        Assert.Equal("ADMIN_REQUIRED", (await member.Client.GetAsync($"/api/v1/communities/{community.Id}/layout")).Code);

        var duplicate = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 3, cols = 3, layoutVersion = community.LayoutVersion, cells = new object[] { Parking(0, 0, "A"), Parking(0, 1, "a") },
        });
        Assert.Equal((HttpStatusCode)422, duplicate.Status);

        var badType = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 3, cols = 3, layoutVersion = community.LayoutVersion, cells = new object[] { new { row = 0, col = 0, type = "SWIMMING_POOL" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badType.Status);
        Assert.Equal("INVALID_JSON", badType.Code);

        var tooBig = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new { rows = 51, cols = 3, layoutVersion = community.LayoutVersion, cells = Array.Empty<object>() });
        Assert.Equal((HttpStatusCode)422, tooBig.Status);
    }

    [Fact]
    public async Task Occupied_slots_cannot_be_removed_renamed_moved_or_cut_off_by_resizing()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 3);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);
        var s3 = community.Slots["S-03"];
        Assert.Equal(HttpStatusCode.Created, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, s3, "check-in"))).Status);
        var version = community.LayoutVersion;

        object[] Without(params object[] extra) => [Parking(0, 0, "S-01"), Parking(0, 1, "S-02"), .. extra];

        var attempts = new Dictionary<string, object>
        {
            ["removed"] = new { rows = 5, cols = 10, layoutVersion = version, cells = Without() },
            ["converted"] = new { rows = 5, cols = 10, layoutVersion = version, cells = Without(new { row = 0, col = 2, type = "WALL" }) },
            ["renamed"] = new { rows = 5, cols = 10, layoutVersion = version, cells = Without(Parking(0, 2, "VIP", s3)) },
            ["moved"] = new { rows = 5, cols = 10, layoutVersion = version, cells = Without(Parking(3, 3, "S-03", s3)) },
            ["resized"] = new { rows = 5, cols = 2, layoutVersion = version, cells = Without() },
        };
        foreach (var (name, body) in attempts)
        {
            var r = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", body);
            Assert.True(r.Status == HttpStatusCode.Conflict && r.Code == "OCCUPIED_SLOT_IMMUTABLE", $"{name}: {r}");
        }

        var map = await Scenario.MapAsync(owner, community.Id);
        var cell = Scenario.Cell(map, "S-03");
        Assert.Equal(s3, cell.GetProperty("slotId").GetGuid());
        Assert.Equal("OCCUPIED", cell.GetProperty("status").GetString());
        Assert.Equal(version, map.GetProperty("layoutVersion").GetInt32());

        // Editing other cells around the occupied spot is fine.
        var ok = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 5, cols = 10, layoutVersion = version, cells = Without(Parking(0, 2, "S-03"), new { row = 2, col = 2, type = "ROAD" }),
        });
        Assert.Equal(HttpStatusCode.OK, ok.Status);
    }

    [Fact]
    public async Task Swapping_names_and_positions_of_available_slots_succeeds()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 3);
        var s1 = community.Slots["S-01"];
        var s2 = community.Slots["S-02"];
        var s3 = community.Slots["S-03"];

        // Swap the names of S-01/S-02 and the positions of S-02/S-03 in one save (would collide on unique indexes if done naively).
        var save = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 5, cols = 10, layoutVersion = community.LayoutVersion,
            cells = new object[] { Parking(0, 0, "S-02", s1), Parking(0, 2, "S-01", s2), Parking(0, 1, "S-03", s3) },
        });
        Assert.True(save.Status == HttpStatusCode.OK, save.ToString());
        Assert.Equal(2, save["summary"].GetProperty("renamed").GetInt32());
        Assert.Equal(2, save["summary"].GetProperty("moved").GetInt32());

        var map = await Scenario.MapAsync(owner, community.Id);
        var byId = Scenario.SlotIds(map);
        Assert.Equal(s1, byId["S-02"]);
        Assert.Equal(s2, byId["S-01"]);
        Assert.Equal(s3, byId["S-03"]);
        Assert.Equal(2, Scenario.Cell(map, "S-01").GetProperty("col").GetInt32());
        Assert.Equal(1, Scenario.Cell(map, "S-03").GetProperty("col").GetInt32());

        // A removed name can be reused by a brand-new slot later; history keeps the archived one.
        var reuse = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 5, cols = 10, layoutVersion = save["layoutVersion"].GetInt32(),
            cells = new object[] { Parking(0, 0, "S-02", s1), Parking(4, 4, "S-01") },
        });
        Assert.Equal(HttpStatusCode.OK, reuse.Status);
        var newId = Scenario.SlotIds(await Scenario.MapAsync(owner, community.Id))["S-01"];
        Assert.NotEqual(s2, newId);
    }
}
