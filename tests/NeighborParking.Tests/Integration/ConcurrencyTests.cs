using System.Net;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

/// <summary>Races that must never corrupt occupancy state, regardless of timing.</summary>
public sealed class ConcurrencyTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    [Fact]
    public async Task Many_members_racing_for_one_spot_produce_exactly_one_winner()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var members = new List<TestUser>();
        for (var i = 0; i < 25; i++) members.Add((await _s.AddMemberAsync(owner, community.Id, $"Racer {i}")).User);
        var slot = community.Slots["S-01"];

        using var start = new ManualResetEventSlim(false);
        var tasks = members.Select(m => Task.Run(async () =>
        {
            start.Wait();
            return await m.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"));
        })).ToList();
        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Single(results, r => r.Status == HttpStatusCode.Created);
        Assert.All(results.Where(r => r.Status != HttpStatusCode.Created), r =>
        {
            Assert.Equal(HttpStatusCode.Conflict, r.Status);
            Assert.Equal("SLOT_ALREADY_OCCUPIED", r.Code);
        });

        var active = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/active");
        var occupancy = Assert.Single(active["occupancies"].EnumerateArray());
        var winner = results.Single(r => r.Status == HttpStatusCode.Created)["occupancy"].GetProperty("userId").GetGuid();
        Assert.Equal(winner, occupancy.GetProperty("userId").GetGuid());
        var cell = Scenario.Cell(await Scenario.MapAsync(owner, community.Id), "S-01");
        Assert.Equal(winner, cell.GetProperty("occupant").GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task One_user_racing_into_many_spots_gets_at_most_one()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 10);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);

        using var start = new ManualResetEventSlim(false);
        var tasks = community.Slots.Values.Select(slot => Task.Run(async () =>
        {
            start.Wait();
            return await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"));
        })).ToList();
        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Single(results, r => r.Status == HttpStatusCode.Created);
        Assert.All(results.Where(r => r.Status != HttpStatusCode.Created), r => Assert.Equal("USER_ALREADY_PARKED", r.Code));
        var map = await Scenario.MapAsync(owner, community.Id);
        Assert.Single(map.GetProperty("cells").EnumerateArray(), c => c.TryGetProperty("status", out var s) && s.GetString() == "OCCUPIED");
    }

    [Fact]
    public async Task Self_check_out_racing_admin_force_check_out_releases_once()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 1);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);
        var slot = community.Slots["S-01"];

        for (var round = 0; round < 5; round++)
        {
            Assert.Equal(HttpStatusCode.Created, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"))).Status);
            using var start = new ManualResetEventSlim(false);
            var self = Task.Run(async () => { start.Wait(); return await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-out")); });
            var forced = Task.Run(async () => { start.Wait(); return await owner.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "force-check-out")); });
            start.Set();
            var results = await Task.WhenAll(self, forced);

            Assert.Single(results, r => r.Status == HttpStatusCode.OK);
            Assert.Single(results, r => r.Code == "SLOT_NOT_OCCUPIED");
            Assert.Equal("AVAILABLE", Scenario.Cell(await Scenario.MapAsync(owner, community.Id), "S-01").GetProperty("status").GetString());
        }

        var history = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history");
        var items = history["items"].EnumerateArray().ToList();
        Assert.Equal(5, items.Count);
        Assert.All(items, o =>
        {
            Assert.Equal(System.Text.Json.JsonValueKind.String, o.GetProperty("checkedOutAt").ValueKind);
            Assert.Contains(o.GetProperty("checkoutType").GetString(), new[] { "SELF", "ADMIN_FORCE" });
        });
    }

    [Fact]
    public async Task Layout_removal_racing_check_in_never_strands_an_occupied_archived_slot()
    {
        var owner = await _s.RegisterAsync();
        var (member, _) = (await _s.RegisterAsync(), Guid.Empty);
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        await _s.JoinAndApproveAsync(owner, member, community.Id);
        var version = community.LayoutVersion;

        for (var round = 0; round < 6; round++)
        {
            var map = await Scenario.MapAsync(owner, community.Id);
            var target = Scenario.SlotIds(map)["S-02"];
            var keep = Scenario.SlotIds(map)["S-01"];

            using var start = new ManualResetEventSlim(false);
            var checkIn = Task.Run(async () => { start.Wait(); return await member.Client.PostAsync(Scenario.SlotPath(community.Id, target, "check-in")); });
            var layout = Task.Run(async () =>
            {
                start.Wait();
                return await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
                {
                    rows = 5, cols = 10, layoutVersion = version,
                    cells = new object[] { new { row = 0, col = 0, type = "PARKING", label = "S-01", slotId = keep } },
                });
            });
            start.Set();
            var (inResult, layoutResult) = (await checkIn, await layout);

            var after = await Scenario.MapAsync(owner, community.Id);
            var slots = Scenario.SlotIds(after);
            if (inResult.Status == HttpStatusCode.Created)
            {
                // Check-in won: the layout must have been refused and the spot must still exist, occupied.
                Assert.Equal("OCCUPIED_SLOT_IMMUTABLE", layoutResult.Code);
                Assert.Equal(target, slots["S-02"]);
                Assert.Equal("OCCUPIED", Scenario.Cell(after, "S-02").GetProperty("status").GetString());
                Assert.Equal(HttpStatusCode.OK, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, target, "check-out"))).Status);
            }
            else
            {
                // Layout won: the spot is gone and the check-in failed cleanly.
                Assert.Equal(HttpStatusCode.OK, layoutResult.Status);
                Assert.Equal("SLOT_NOT_FOUND", inResult.Code);
                Assert.False(slots.ContainsKey("S-02"));
                version = layoutResult["layoutVersion"].GetInt32();
            }

            var active = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/active");
            Assert.Empty(active["occupancies"].EnumerateArray());

            // Restore S-02 for the next round.
            version = (await Scenario.MapAsync(owner, community.Id)).GetProperty("layoutVersion").GetInt32();
            var restore = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
            {
                rows = 5, cols = 10, layoutVersion = version,
                cells = new object[]
                {
                    new { row = 0, col = 0, type = "PARKING", label = "S-01", slotId = (Guid?)keep },
                    new { row = 0, col = 1, type = "PARKING", label = "S-02", slotId = (Guid?)null },
                },
            });
            Assert.Equal(HttpStatusCode.OK, restore.Status);
            version = restore["layoutVersion"].GetInt32();
        }

        // Every occupancy ever created is closed and refers to a slot that was never archived while occupied.
        var history = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history?pageSize=100");
        Assert.All(history["items"].EnumerateArray(), o => Assert.Equal(System.Text.Json.JsonValueKind.String, o.GetProperty("checkedOutAt").ValueKind));
    }
}
