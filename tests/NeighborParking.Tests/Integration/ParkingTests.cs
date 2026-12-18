using System.Net;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class ParkingTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    [Fact]
    public async Task Map_merges_static_layout_and_slots()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 3);
        var map = await Scenario.MapAsync(owner, community.Id);

        Assert.Equal(5, map.GetProperty("rows").GetInt32());
        Assert.Equal(10, map.GetProperty("cols").GetInt32());
        Assert.Equal("OWNER", map.GetProperty("viewerRole").GetString());
        var cells = map.GetProperty("cells").EnumerateArray().ToList();
        Assert.Equal(5, cells.Count); // 3 parking + road + gate
        Assert.All(cells.Where(c => c.GetProperty("type").GetString() == "PARKING"), c => Assert.Equal("AVAILABLE", c.GetProperty("status").GetString()));
        Assert.Equal("ENTRY_GATE", cells.Single(c => c.GetProperty("row").GetInt32() == 1 && c.GetProperty("col").GetInt32() == 1).GetProperty("type").GetString());
        // Sorted row-major.
        Assert.Equal(cells.OrderBy(c => c.GetProperty("row").GetInt32()).ThenBy(c => c.GetProperty("col").GetInt32()).Select(c => c.ToString()), cells.Select(c => c.ToString()));
    }

    [Fact]
    public async Task Check_in_and_check_out_update_the_map_and_version()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id, "Nora", "Nissan Leaf", "LEAF-1");
        var slot = community.Slots["S-01"];
        var before = (await Scenario.MapAsync(member, community.Id)).GetProperty("mapVersion").GetInt64();

        var checkIn = await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"));
        Assert.Equal(HttpStatusCode.Created, checkIn.Status);
        Assert.Equal(before + 1, checkIn["occupancy"].GetProperty("mapVersion").GetInt64());

        // A repeated click is idempotent rather than an error.
        var retry = await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"));
        Assert.Equal(HttpStatusCode.OK, retry.Status);
        Assert.Equal(checkIn["occupancy"].GetProperty("occupancyId").GetGuid(), retry["occupancy"].GetProperty("occupancyId").GetGuid());

        var map = await Scenario.MapAsync(member, community.Id);
        Assert.Equal(before + 1, map.GetProperty("mapVersion").GetInt64());
        Assert.Equal(slot, map.GetProperty("viewerActiveSlotId").GetGuid());
        var cell = Scenario.Cell(map, "S-01");
        Assert.Equal("OCCUPIED", cell.GetProperty("status").GetString());
        Assert.True(cell.GetProperty("occupant").GetProperty("isMe").GetBoolean());

        var dashboard = await member.Client.GetAsync("/api/v1/dashboard");
        Assert.Contains(dashboard["activeParking"].EnumerateArray(), p => p.GetProperty("slotId").GetGuid() == slot);

        var second = await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-02"], "check-in"));
        Assert.Equal(HttpStatusCode.Conflict, second.Status);
        Assert.Equal("USER_ALREADY_PARKED", second.Code);

        var checkOut = await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-out"));
        Assert.Equal(HttpStatusCode.OK, checkOut.Status);
        Assert.Equal(before + 2, checkOut["occupancy"].GetProperty("mapVersion").GetInt64());
        Assert.Equal("AVAILABLE", Scenario.Cell(await Scenario.MapAsync(member, community.Id), "S-01").GetProperty("status").GetString());

        var again = await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-out"));
        Assert.Equal("SLOT_NOT_OCCUPIED", again.Code);

        var history = await member.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history");
        var entry = history["items"].EnumerateArray().Single();
        Assert.Equal("SELF", entry.GetProperty("checkInType").GetString());
        Assert.Equal("SELF", entry.GetProperty("checkoutType").GetString());
        Assert.Equal("Nissan Leaf", entry.GetProperty("vehicleName").GetString());
    }

    [Fact]
    public async Task Occupant_details_are_shaped_by_viewer_role()
    {
        var owner = await _s.RegisterAsync("Owner");
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var (parker, _) = await _s.AddMemberAsync(owner, community.Id, "Pat Parker", "Porsche 911", "PARK-99");
        var (neighbor, _) = await _s.AddMemberAsync(owner, community.Id, "Neil Neighbor");
        await parker.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-in"));

        var neighborMap = await Scenario.MapAsync(neighbor, community.Id);
        var seenByNeighbor = Scenario.Cell(neighborMap, "S-01").GetProperty("occupant");
        Assert.Equal("Pat Parker", seenByNeighbor.GetProperty("fullName").GetString());
        Assert.Equal("Porsche 911", seenByNeighbor.GetProperty("vehicleName").GetString());
        Assert.False(seenByNeighbor.GetProperty("isMe").GetBoolean());
        foreach (var hidden in new[] { "licensePlate", "email", "phone", "checkInType", "occupancyId" })
        {
            Assert.False(seenByNeighbor.TryGetProperty(hidden, out _), $"Members must not see '{hidden}'.");
        }
        Assert.DoesNotContain("PARK-99", neighborMap.ToString(), StringComparison.Ordinal);

        var seenBySelf = Scenario.Cell(await Scenario.MapAsync(parker, community.Id), "S-01").GetProperty("occupant");
        Assert.Equal("PARK-99", seenBySelf.GetProperty("licensePlate").GetString());
        Assert.False(seenBySelf.TryGetProperty("email", out _));

        var seenByAdmin = Scenario.Cell(await Scenario.MapAsync(owner, community.Id), "S-01").GetProperty("occupant");
        Assert.Equal("PARK-99", seenByAdmin.GetProperty("licensePlate").GetString());
        Assert.Equal(parker.Email, seenByAdmin.GetProperty("email").GetString());
        Assert.Equal("+15550001111", seenByAdmin.GetProperty("phone").GetString());
        Assert.Equal("SELF", seenByAdmin.GetProperty("checkInType").GetString());

        // Active occupancy list follows the same rule.
        var active = await neighbor.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/active");
        Assert.DoesNotContain("PARK-99", active.Raw, StringComparison.Ordinal);
        var adminActive = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/active");
        Assert.Contains("PARK-99", adminActive.Raw, StringComparison.Ordinal);

        // Members only see their own history.
        var neighborHistory = await neighbor.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history?userId={parker.Id}");
        Assert.Empty(neighborHistory["items"].EnumerateArray());
    }

    [Fact]
    public async Task Members_cannot_release_or_force_but_admins_can()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 3);
        var (parker, _) = await _s.AddMemberAsync(owner, community.Id, "Parker");
        var (other, _) = await _s.AddMemberAsync(owner, community.Id, "Other");
        var (target, _) = await _s.AddMemberAsync(owner, community.Id, "Target");
        var s1 = community.Slots["S-01"];
        var s2 = community.Slots["S-02"];
        await parker.Client.PostAsync(Scenario.SlotPath(community.Id, s1, "check-in"));

        var steal = await other.Client.PostAsync(Scenario.SlotPath(community.Id, s1, "check-out"));
        Assert.Equal(HttpStatusCode.Forbidden, steal.Status);
        Assert.Equal("NOT_SLOT_OCCUPANT", steal.Code);
        Assert.Equal("ADMIN_REQUIRED", (await other.Client.PostAsync(Scenario.SlotPath(community.Id, s1, "force-check-out"))).Code);
        Assert.Equal("ADMIN_REQUIRED", (await other.Client.PostAsync(Scenario.SlotPath(community.Id, s2, "force-check-in"), new { userId = target.Id })).Code);
        Assert.Equal("SLOT_ALREADY_OCCUPIED", (await other.Client.PostAsync(Scenario.SlotPath(community.Id, s1, "check-in"))).Code);

        var forceOut = await owner.Client.PostAsync(Scenario.SlotPath(community.Id, s1, "force-check-out"));
        Assert.Equal(HttpStatusCode.OK, forceOut.Status);

        var forceIn = await owner.Client.PostAsync(Scenario.SlotPath(community.Id, s2, "force-check-in"), new { userId = target.Id });
        Assert.Equal(HttpStatusCode.Created, forceIn.Status);
        Assert.Equal(target.Id, forceIn["occupancy"].GetProperty("userId").GetGuid());

        // The forced member cannot be assigned a second spot.
        var duplicate = await owner.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-03"], "force-check-in"), new { userId = target.Id });
        Assert.Equal("USER_ALREADY_PARKED", duplicate.Code);

        // Non-members cannot be assigned.
        var stranger = await _s.RegisterAsync();
        var invalid = await owner.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-03"], "force-check-in"), new { userId = stranger.Id });
        Assert.Equal("MEMBERSHIP_REQUIRED", invalid.Code);

        var history = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history");
        var items = history["items"].EnumerateArray().ToList();
        Assert.Contains(items, o => o.TryGetProperty("checkoutType", out var t) && t.GetString() == "ADMIN_FORCE");
        var forced = items.Single(o => o.GetProperty("userId").GetGuid() == target.Id);
        Assert.Equal("ADMIN_FORCE", forced.GetProperty("checkInType").GetString());
        Assert.Equal("Test User", forced.GetProperty("checkedInByName").GetString());
    }

    [Fact]
    public async Task Slot_ids_from_another_community_are_not_reachable()
    {
        var owner = await _s.RegisterAsync();
        var a = await _s.CommunityWithSlotsAsync(owner, 2);
        var b = await _s.CommunityWithSlotsAsync(owner, 2);
        var slotOfA = a.Slots["S-01"];

        foreach (var action in new[] { "check-in", "force-check-out" })
        {
            var r = await owner.Client.PostAsync(Scenario.SlotPath(b.Id, slotOfA, action));
            Assert.Equal(HttpStatusCode.NotFound, r.Status);
            Assert.Equal("SLOT_NOT_FOUND", r.Code);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync($"/api/v1/communities/{b.Id}/slots/{slotOfA}")).Status);
        Assert.Equal("AVAILABLE", Scenario.Cell(await Scenario.MapAsync(owner, a.Id), "S-01").GetProperty("status").GetString());

        // A member of B only cannot use A's ids through A's route either.
        var (memberOfB, _) = await _s.AddMemberAsync(owner, b.Id);
        var r2 = await memberOfB.Client.PostAsync(Scenario.SlotPath(a.Id, slotOfA, "check-in"));
        Assert.Equal("COMMUNITY_NOT_FOUND", r2.Code);
        var bMap = await Scenario.MapAsync(memberOfB, b.Id);
        Assert.DoesNotContain(slotOfA.ToString(), bMap.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Archived_community_disappears_for_everyone()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 1);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);
        await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-in"));
        var name = (await owner.Client.GetAsync($"/api/v1/communities/{community.Id}"))["community"].GetProperty("name").GetString();

        Assert.Equal("OWNER_REQUIRED", (await member.Client.PostAsync($"/api/v1/communities/{community.Id}/archive", new { confirmName = name })).Code);
        Assert.Equal((HttpStatusCode)422, (await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/archive", new { confirmName = "wrong" })).Status);
        Assert.Equal("ACTIVE_OCCUPANCY_EXISTS", (await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/archive", new { confirmName = name })).Code);

        await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-out"));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/archive", new { confirmName = name })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/map")).Status);
        Assert.DoesNotContain((await member.Client.GetAsync("/api/v1/dashboard"))["communities"].EnumerateArray(), c => c.GetProperty("id").GetGuid() == community.Id);
    }
}
