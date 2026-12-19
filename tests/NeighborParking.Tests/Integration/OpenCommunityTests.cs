using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeighborParking.Api.Data;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class OpenCommunityTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    [Fact]
    public async Task Joining_an_open_community_makes_you_a_member_at_once()
    {
        var owner = await _s.RegisterAsync("Open Owner");
        var create = await owner.Client.PostAsync("/api/v1/communities", new { name = "Free Lot " + Guid.NewGuid().ToString("N")[..6], gridRows = 4, gridCols = 6, joinPolicy = "OPEN" });
        Assert.Equal(HttpStatusCode.Created, create.Status);
        var id = create["community"].GetProperty("id").GetGuid();
        Assert.Equal("OPEN", create["community"].GetProperty("joinPolicy").GetString());

        var visitor = await _s.RegisterAsync("Visitor");
        var join = await visitor.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Created, join.Status);
        Assert.Equal("APPROVED", join["status"].GetString());

        // The map opens right away, and the owner has nothing to approve.
        var map = await visitor.Client.GetAsync($"/api/v1/communities/{id}/map");
        Assert.Equal(HttpStatusCode.OK, map.Status);
        var requests = await owner.Client.GetAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Empty(requests["requests"].EnumerateArray());
    }

    [Fact]
    public async Task Approval_communities_still_queue_requests_and_banned_people_stay_out_of_open_ones()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner);
        var visitor = await _s.RegisterAsync();
        var join = await visitor.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal("PENDING", join["status"].GetString());

        // Switch to open; a banned member still cannot get back in.
        var approve = await owner.Client.PostAsync($"/api/v1/communities/{id}/join-requests/{join["membershipId"].GetGuid()}/approve");
        Assert.Equal(HttpStatusCode.OK, approve.Status);
        var patch = await owner.Client.PatchAsync($"/api/v1/communities/{id}", new { name = (await owner.Client.GetAsync($"/api/v1/communities/{id}"))["community"].GetProperty("name").GetString(), joinPolicy = "OPEN" });
        Assert.Equal("OPEN", patch["community"].GetProperty("joinPolicy").GetString());
        var ban = await owner.Client.PostAsync($"/api/v1/communities/{id}/members/{join["membershipId"].GetGuid()}/ban", new { reason = "test" });
        Assert.Equal(HttpStatusCode.OK, ban.Status);
        var again = await visitor.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Forbidden, again.Status);
    }

    [Fact]
    public async Task Unknown_join_policy_and_vehicle_type_are_rejected()
    {
        var owner = await _s.RegisterAsync();
        var bad = await owner.Client.PostAsync("/api/v1/communities", new { name = "Bad Policy", gridRows = 3, gridCols = 3, joinPolicy = "WHOEVER" });
        Assert.Equal((HttpStatusCode)422, bad.Status);

        var update = await owner.Client.PatchAsync("/api/v1/me", new { fullName = "Owner", phone = "+1 555 000 1111", vehicleName = "Spaceship", licensePlate = "X-1", vehicleType = "ROCKET" });
        Assert.Equal((HttpStatusCode)422, update.Status);
    }

    [Fact]
    public async Task Vehicle_type_is_saved_on_the_profile_and_shown_on_the_map_while_parked()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var me = await owner.Client.PatchAsync("/api/v1/me", new { fullName = "Biker", phone = "+1 555 000 1111", vehicleName = "Yamaha FZ", licensePlate = "BIKE-7", vehicleType = "MOTORCYCLE" });
        Assert.Equal("MOTORCYCLE", me["user"].GetProperty("vehicleType").GetString());

        var checkIn = await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/slots/{community.Slots["S-01"]}/check-in");
        Assert.Equal(HttpStatusCode.Created, checkIn.Status);
        var map = await Scenario.MapAsync(owner, community.Id);
        var cell = map.GetProperty("cells").EnumerateArray().Single(c => c.TryGetProperty("slotId", out var s) && s.GetGuid() == community.Slots["S-01"]);
        Assert.Equal("MOTORCYCLE", cell.GetProperty("occupant").GetProperty("vehicleType").GetString());

        // Changing the profile later doesn't rewrite the vehicle of the current parking.
        await owner.Client.PatchAsync("/api/v1/me", new { fullName = "Biker", phone = "+1 555 000 1111", vehicleName = "Toyota Hiace", licensePlate = "VAN-7", vehicleType = "MICROBUS" });
        map = await Scenario.MapAsync(owner, community.Id);
        cell = map.GetProperty("cells").EnumerateArray().Single(c => c.TryGetProperty("slotId", out var s) && s.GetGuid() == community.Slots["S-01"]);
        Assert.Equal("MOTORCYCLE", cell.GetProperty("occupant").GetProperty("vehicleType").GetString());
    }

    [Fact]
    public async Task Discover_lists_up_to_ten_communities_you_have_not_joined()
    {
        var owner = await _s.RegisterAsync();
        var mine = await _s.CreateCommunityAsync(owner);
        for (var i = 0; i < 3; i++)
        {
            var other = await _s.RegisterAsync();
            await _s.CreateCommunityAsync(other);
        }

        var r = await owner.Client.GetAsync("/api/v1/communities/discover");
        Assert.Equal(HttpStatusCode.OK, r.Status);
        var results = r["results"].EnumerateArray().ToList();
        Assert.InRange(results.Count, 3, 10);
        Assert.DoesNotContain(results, x => x.GetProperty("id").GetGuid() == mine);
        Assert.All(results, x =>
        {
            Assert.True(x.TryGetProperty("joinPolicy", out _));
            Assert.True(x.TryGetProperty("totalSpots", out _));
            Assert.False(x.TryGetProperty("address", out _));
        });
    }

    [Fact]
    public async Task Showcase_seeder_creates_ten_sample_communities_once()
    {
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ShowcaseSeeder>().SeedAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<ShowcaseSeeder>().SeedAsync(CancellationToken.None);
        }
        await using var check = fixture.Factory.Services.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var samples = await db.Communities.Where(c => c.IsSample).ToListAsync();
        Assert.Equal(10, samples.Count);
        Assert.Contains(samples, c => c.JoinPolicy == NeighborParking.Api.Domain.JoinPolicy.Open);
        Assert.Contains(samples, c => c.JoinPolicy == NeighborParking.Api.Domain.JoinPolicy.Approval);
        var parked = await db.Occupancies.CountAsync(o => o.CheckedOutAt == null && samples.Select(s => s.Id).Contains(o.CommunityId));
        Assert.True(parked > 20, $"Only {parked} sample vehicles are parked.");
        var types = await db.Occupancies.Where(o => samples.Select(s => s.Id).Contains(o.CommunityId)).Select(o => o.VehicleTypeSnapshot).Distinct().CountAsync();
        Assert.True(types >= 4, "Sample parking should show a mix of vehicle types.");

        // A visitor can open an open sample community right away.
        var visitor = await _s.RegisterAsync();
        var open = samples.First(c => c.JoinPolicy == NeighborParking.Api.Domain.JoinPolicy.Open);
        var join = await visitor.Client.PostAsync($"/api/v1/communities/{open.Id}/join-requests");
        Assert.Equal("APPROVED", join["status"].GetString());
        var map = await Scenario.MapAsync(visitor, open.Id);
        Assert.Contains(map.GetProperty("cells").EnumerateArray(), c => c.TryGetProperty("occupant", out _));
    }
}
