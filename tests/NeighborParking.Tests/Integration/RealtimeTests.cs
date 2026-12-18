using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class RealtimeTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    private sealed class Listener : IAsyncDisposable
    {
        private readonly Channel<JsonElement> _events = Channel.CreateUnbounded<JsonElement>();
        private readonly List<JsonElement> _seen = [];

        public required HubConnection Connection { get; init; }

        public void Attach() => Connection.On<JsonElement>("Event", e => _events.Writer.TryWrite(e.Clone()));

        /// <summary>Waits for an event matching <paramref name="predicate"/>, keeping every event seen.</summary>
        public async Task<JsonElement> WaitForAsync(Func<JsonElement, bool> predicate, TimeSpan? timeout = null)
        {
            var existing = _seen.FirstOrDefault(predicate);
            if (existing.ValueKind != JsonValueKind.Undefined) return existing;
            using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
            while (true)
            {
                var e = await _events.Reader.ReadAsync(cts.Token);
                _seen.Add(e);
                if (predicate(e)) return e;
            }
        }

        /// <summary>Collects everything that arrives within <paramref name="window"/>.</summary>
        public async Task<List<JsonElement>> DrainAsync(TimeSpan window)
        {
            using var cts = new CancellationTokenSource(window);
            try
            {
                while (true) _seen.Add(await _events.Reader.ReadAsync(cts.Token));
            }
            catch (OperationCanceledException)
            {
            }
            return [.. _seen];
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }

    private async Task<Listener> ConnectAsync(TestUser user)
    {
        var server = fixture.Factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/parking"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.Headers["Cookie"] = $"np_session={user.Client.SessionCookie}";
            })
            .Build();
        var listener = new Listener { Connection = connection };
        listener.Attach();
        await connection.StartAsync();
        return listener;
    }

    private static bool Is(JsonElement e, string type, Guid? communityId = null) =>
        e.GetProperty("type").GetString() == type &&
        (communityId is null || (e.TryGetProperty("communityId", out var c) && c.GetGuid() == communityId));

    [Fact]
    public async Task Unauthenticated_connections_are_refused()
    {
        var server = fixture.Factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/parking"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task Non_members_cannot_subscribe()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CreateCommunityAsync(owner);
        var outsider = await _s.RegisterAsync();
        await using var listener = await ConnectAsync(outsider);

        var ex = await Assert.ThrowsAsync<HubException>(() => listener.Connection.InvokeAsync<long>("Subscribe", community));
        Assert.Contains("COMMUNITY_ACCESS_DENIED", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Events_stay_inside_their_community_and_carry_the_map_version()
    {
        var ownerA = await _s.RegisterAsync("Owner A");
        var ownerB = await _s.RegisterAsync("Owner B");
        var a = await _s.CommunityWithSlotsAsync(ownerA, 2);
        var b = await _s.CommunityWithSlotsAsync(ownerB, 2);
        var (memberA, _) = await _s.AddMemberAsync(ownerA, a.Id, "Member A", "Golf", "SECRET-PLATE");

        await using var listenerA = await ConnectAsync(ownerA);
        await using var listenerB = await ConnectAsync(ownerB);
        var versionA = await listenerA.Connection.InvokeAsync<long>("Subscribe", a.Id);
        await listenerB.Connection.InvokeAsync<long>("Subscribe", b.Id);

        var slot = a.Slots["S-01"];
        Assert.Equal(HttpStatusCode.Created, (await memberA.Client.PostAsync(Scenario.SlotPath(a.Id, slot, "check-in"))).Status);

        var occupied = await listenerA.WaitForAsync(e => Is(e, "SLOT_OCCUPIED", a.Id));
        Assert.Equal(slot, occupied.GetProperty("slotId").GetGuid());
        Assert.Equal(versionA + 1, occupied.GetProperty("mapVersion").GetInt64());
        Assert.Equal("OCCUPIED", occupied.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal("Member A", occupied.GetProperty("data").GetProperty("occupant").GetProperty("fullName").GetString());
        // Broadcast payloads never carry role-restricted fields.
        Assert.DoesNotContain("SECRET-PLATE", occupied.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(memberA.Email, occupied.ToString(), StringComparison.Ordinal);

        await memberA.Client.PostAsync(Scenario.SlotPath(a.Id, slot, "check-out"));
        var released = await listenerA.WaitForAsync(e => Is(e, "SLOT_RELEASED", a.Id));
        Assert.Equal(versionA + 2, released.GetProperty("mapVersion").GetInt64());

        var seenByB = await listenerB.DrainAsync(TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(seenByB, e => e.TryGetProperty("communityId", out var c) && c.GetGuid() == a.Id);
    }

    [Fact]
    public async Task Layout_and_membership_changes_are_announced()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 1);
        await using var listener = await ConnectAsync(owner);
        await listener.Connection.InvokeAsync<long>("Subscribe", community.Id);

        var applicant = await _s.RegisterAsync();
        await using var applicantListener = await ConnectAsync(applicant);
        var join = await applicant.Client.PostAsync($"/api/v1/communities/{community.Id}/join-requests");
        var requested = await listener.WaitForAsync(e => Is(e, "MEMBERSHIP_UPDATED", community.Id) && e.GetProperty("data").GetProperty("kind").GetString() == "JOIN_REQUESTED");
        Assert.Equal(join["membershipId"].GetGuid(), requested.GetProperty("data").GetProperty("membershipId").GetGuid());

        // The applicant learns about the approval on their personal channel without subscribing to the community.
        await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/join-requests/{join["membershipId"].GetGuid()}/approve");
        await applicantListener.WaitForAsync(e => Is(e, "MEMBERSHIP_UPDATED", community.Id) && e.GetProperty("data").GetProperty("kind").GetString() == "APPROVED");

        var save = await owner.Client.PutAsync($"/api/v1/communities/{community.Id}/layout", new
        {
            rows = 5, cols = 10, layoutVersion = community.LayoutVersion, cells = new object[] { new { row = 0, col = 0, type = "PARKING", label = "S-01" } },
        });
        var layout = await listener.WaitForAsync(e => Is(e, "LAYOUT_UPDATED", community.Id));
        Assert.Equal(save["mapVersion"].GetInt64(), layout.GetProperty("mapVersion").GetInt64());
        Assert.Equal(save["layoutVersion"].GetInt32(), layout.GetProperty("data").GetProperty("layoutVersion").GetInt32());
    }

    [Fact]
    public async Task Removed_member_is_revoked_and_stops_receiving_events()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var (member, membershipId) = await _s.AddMemberAsync(owner, community.Id);

        await using var ownerListener = await ConnectAsync(owner);
        await using var memberListener = await ConnectAsync(member);
        await ownerListener.Connection.InvokeAsync<long>("Subscribe", community.Id);
        await memberListener.Connection.InvokeAsync<long>("Subscribe", community.Id);

        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/members/{membershipId}/remove")).Status);
        var revoked = await memberListener.WaitForAsync(e => Is(e, "ACCESS_REVOKED", community.Id));
        Assert.Equal("REMOVED", revoked.GetProperty("data").GetProperty("reason").GetString());

        // A later event reaches the owner but not the removed member.
        await owner.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-in"));
        await ownerListener.WaitForAsync(e => Is(e, "SLOT_OCCUPIED", community.Id));
        var memberEvents = await memberListener.DrainAsync(TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(memberEvents, e => Is(e, "SLOT_OCCUPIED"));

        // Re-subscribing is refused.
        await Assert.ThrowsAsync<HubException>(() => memberListener.Connection.InvokeAsync<long>("Subscribe", community.Id));
    }

    [Fact]
    public async Task Logout_disconnects_live_connections_of_that_session()
    {
        var user = await _s.RegisterAsync();
        await using var listener = await ConnectAsync(user);
        var closed = new TaskCompletionSource();
        listener.Connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };

        await user.Client.PostAsync("/api/v1/auth/logout");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HubConnectionState.Disconnected, listener.Connection.State);
    }
}
