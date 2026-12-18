using System.Net;
using System.Text.Json;
using NeighborParking.Tests.Infrastructure;

namespace NeighborParking.Tests.Integration;

public sealed class MembershipTests(ApiFixture fixture)
{
    private readonly Scenario _s = new(fixture);

    [Fact]
    public async Task Creator_becomes_sole_owner_and_sees_the_community_on_the_dashboard()
    {
        var owner = await _s.RegisterAsync("Owner One");
        var id = await _s.CreateCommunityAsync(owner, "Maple Court");

        var detail = await owner.Client.GetAsync($"/api/v1/communities/{id}");
        Assert.Equal("OWNER", detail["community"].GetProperty("role").GetString());
        Assert.Equal(owner.Id, detail["community"].GetProperty("ownerUserId").GetGuid());
        Assert.Equal(1, detail["community"].GetProperty("memberCount").GetInt32());

        var dashboard = await owner.Client.GetAsync("/api/v1/dashboard");
        var card = dashboard["communities"].EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id);
        Assert.Equal("OWNER", card.GetProperty("role").GetString());
        Assert.Equal(0, card.GetProperty("pendingRequestCount").GetInt32());
    }

    [Fact]
    public async Task Search_exposes_only_discovery_fields_to_outsiders()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner, "Hidden Gardens " + Guid.NewGuid().ToString("N")[..6], address: "Secret Street 9");
        var code = (await owner.Client.GetAsync($"/api/v1/communities/{id}"))["community"].GetProperty("code").GetString()!;

        var outsider = await _s.RegisterAsync();
        var byCode = await outsider.Client.GetAsync($"/api/v1/communities/search?q={code[..4]}-{code[4..].ToLowerInvariant()}");
        var result = byCode["results"].EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
        Assert.False(result.TryGetProperty("address", out _));
        Assert.False(result.TryGetProperty("membershipStatus", out _));
        Assert.DoesNotContain("Secret Street", byCode.Raw, StringComparison.Ordinal);

        var byName = await outsider.Client.GetAsync("/api/v1/communities/search?q=hidden%20gardens");
        Assert.Contains(byName["results"].EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);

        // LIKE wildcards are literal, so "%" does not match everything.
        var wildcard = await outsider.Client.GetAsync("/api/v1/communities/search?q=%25%25");
        Assert.Empty(wildcard["results"].EnumerateArray());

        // Outsiders cannot open the community, map or members.
        foreach (var path in new[] { "", "/map", "/members", "/layout", "/occupancies/active" })
        {
            var r = await outsider.Client.GetAsync($"/api/v1/communities/{id}{path}");
            Assert.Equal(HttpStatusCode.NotFound, r.Status);
            Assert.Equal("COMMUNITY_NOT_FOUND", r.Code);
        }
    }

    [Fact]
    public async Task Join_request_is_idempotent_and_approval_grants_access()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner);
        var applicant = await _s.RegisterAsync("Applicant");

        var first = await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Created, first.Status);
        var second = await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Equal(first["membershipId"].GetGuid(), second["membershipId"].GetGuid());

        var requests = await owner.Client.GetAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Single(requests["requests"].EnumerateArray());

        var mine = await applicant.Client.GetAsync("/api/v1/memberships/requests/mine");
        Assert.Contains(mine["requests"].EnumerateArray(), r => r.GetProperty("communityId").GetGuid() == id && r.GetProperty("status").GetString() == "PENDING");

        // Pending applicants cannot see private data; a member cannot approve.
        Assert.Equal(HttpStatusCode.NotFound, (await applicant.Client.GetAsync($"/api/v1/communities/{id}/map")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests/{first["membershipId"].GetGuid()}/approve")).Status);

        var approve = await owner.Client.PostAsync($"/api/v1/communities/{id}/join-requests/{first["membershipId"].GetGuid()}/approve");
        Assert.Equal(HttpStatusCode.OK, approve.Status);
        var again = await owner.Client.PostAsync($"/api/v1/communities/{id}/join-requests/{first["membershipId"].GetGuid()}/approve");
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        Assert.Equal("REQUEST_ALREADY_DECIDED", again.Code);

        Assert.Equal(HttpStatusCode.OK, (await applicant.Client.GetAsync($"/api/v1/communities/{id}/map")).Status);
        Assert.Equal(HttpStatusCode.OK, (await applicant.Client.GetAsync($"/api/v1/communities/{id}/members")).Status);
        var joinAgain = await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal("ALREADY_MEMBER", joinAgain.Code);
    }

    [Fact]
    public async Task Rejected_user_has_no_access_but_may_request_again()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner);
        var applicant = await _s.RegisterAsync();
        var join = await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        var reject = await owner.Client.PostAsync($"/api/v1/communities/{id}/join-requests/{join["membershipId"].GetGuid()}/reject", new { reason = "Not a resident" });
        Assert.Equal(HttpStatusCode.OK, reject.Status);

        var map = await applicant.Client.GetAsync($"/api/v1/communities/{id}/map");
        Assert.Equal(HttpStatusCode.NotFound, map.Status);
        Assert.Equal("COMMUNITY_NOT_FOUND", map.Code);

        var mine = await applicant.Client.GetAsync("/api/v1/memberships/requests/mine");
        var rejected = mine["requests"].EnumerateArray().Single(r => r.GetProperty("communityId").GetGuid() == id);
        Assert.Equal("REJECTED", rejected.GetProperty("status").GetString());
        Assert.Equal("Not a resident", rejected.GetProperty("reason").GetString());

        var retry = await applicant.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(join["membershipId"].GetGuid(), retry["membershipId"].GetGuid()); // same record reopened
    }

    [Fact]
    public async Task Ban_blocks_access_and_new_requests_until_unbanned()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner);
        var (member, membershipId) = await _s.AddMemberAsync(owner, id);

        var ban = await owner.Client.PostAsync($"/api/v1/communities/{id}/members/{membershipId}/ban", new { reason = "Abuse" });
        Assert.Equal(HttpStatusCode.OK, ban.Status);
        Assert.Equal("COMMUNITY_NOT_FOUND", (await member.Client.GetAsync($"/api/v1/communities/{id}/map")).Code);

        var rerequest = await member.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Forbidden, rerequest.Status);
        Assert.Equal("MEMBERSHIP_BANNED", rerequest.Code);

        var banned = await owner.Client.GetAsync($"/api/v1/communities/{id}/members?status=BANNED");
        Assert.Contains(banned["members"].EnumerateArray(), m => m.GetProperty("membershipId").GetGuid() == membershipId);
        Assert.Equal(HttpStatusCode.NotFound, (await member.Client.GetAsync($"/api/v1/communities/{id}/members?status=BANNED")).Status);

        // Regular members cannot list banned people.
        var (bystander, _) = await _s.AddMemberAsync(owner, id, "Bystander");
        var bystanderView = await bystander.Client.GetAsync($"/api/v1/communities/{id}/members?status=BANNED");
        Assert.Equal(HttpStatusCode.Forbidden, bystanderView.Status);
        Assert.Equal("ADMIN_REQUIRED", bystanderView.Code);

        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PostAsync($"/api/v1/communities/{id}/members/{membershipId}/unban")).Status);
        var afterUnban = await member.Client.PostAsync($"/api/v1/communities/{id}/join-requests");
        Assert.Equal(HttpStatusCode.Created, afterUnban.Status);
        Assert.Equal("PENDING", afterUnban["status"].GetString());
        // Unbanning restores the right to ask, not membership itself.
        Assert.Equal(HttpStatusCode.NotFound, (await member.Client.GetAsync($"/api/v1/communities/{id}/map")).Status);
    }

    [Fact]
    public async Task Member_directory_hides_contact_details_from_regular_members()
    {
        var owner = await _s.RegisterAsync("Olivia Owner", "Volvo", "OWN-1");
        var id = await _s.CreateCommunityAsync(owner);
        var (member, _) = await _s.AddMemberAsync(owner, id, "Mia Member", "Mini", "MEM-7");

        var memberView = await member.Client.GetAsync($"/api/v1/communities/{id}/members");
        var ownerRow = memberView["members"].EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == owner.Id);
        Assert.Equal("Olivia Owner", ownerRow.GetProperty("fullName").GetString());
        Assert.Equal("Volvo", ownerRow.GetProperty("vehicleName").GetString());
        Assert.Equal("OWNER", ownerRow.GetProperty("role").GetString());
        foreach (var hidden in new[] { "email", "phone", "licensePlate", "status", "activeSlot", "joinedAt" })
        {
            Assert.False(ownerRow.TryGetProperty(hidden, out _), $"Regular members must not receive '{hidden}'.");
        }
        Assert.DoesNotContain(owner.Email, memberView.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("OWN-1", memberView.Raw, StringComparison.Ordinal);

        // Their own row includes their own details.
        var selfRow = memberView["members"].EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == member.Id);
        Assert.True(selfRow.GetProperty("isMe").GetBoolean());
        Assert.Equal("MEM-7", selfRow.GetProperty("licensePlate").GetString());

        var adminView = await owner.Client.GetAsync($"/api/v1/communities/{id}/members");
        var memberRow = adminView["members"].EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == member.Id);
        Assert.Equal(member.Email, memberRow.GetProperty("email").GetString());
        Assert.Equal("+15550001111", memberRow.GetProperty("phone").GetString());
        Assert.Equal("MEM-7", memberRow.GetProperty("licensePlate").GetString());
        Assert.Equal("APPROVED", memberRow.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, memberRow.GetProperty("joinedAt").ValueKind);
    }

    [Fact]
    public async Task Role_rules_promote_demote_and_protect_the_owner()
    {
        var owner = await _s.RegisterAsync();
        var id = await _s.CreateCommunityAsync(owner);
        var (admin, adminMembership) = await _s.AddMemberAsync(owner, id, "Ada Admin");
        var (member, memberMembership) = await _s.AddMemberAsync(owner, id, "Max Member");

        Assert.Equal("ADMIN", (await owner.Client.PatchAsync($"/api/v1/communities/{id}/members/{adminMembership}/role", new { role = "admin" }))["role"].GetString());

        // A regular member cannot change roles.
        Assert.Equal("ADMIN_REQUIRED", (await member.Client.PatchAsync($"/api/v1/communities/{id}/members/{adminMembership}/role", new { role = "MEMBER" })).Code);

        // An admin cannot touch the owner or promote anyone to owner.
        var ownerMembership = (await owner.Client.GetAsync($"/api/v1/communities/{id}/members"))["members"].EnumerateArray()
            .Single(m => m.GetProperty("role").GetString() == "OWNER").GetProperty("membershipId").GetGuid();
        Assert.Equal("OWNER_PROTECTED", (await admin.Client.PatchAsync($"/api/v1/communities/{id}/members/{ownerMembership}/role", new { role = "MEMBER" })).Code);
        Assert.Equal("OWNER_PROTECTED", (await admin.Client.PostAsync($"/api/v1/communities/{id}/members/{ownerMembership}/remove")).Code);
        Assert.Equal((HttpStatusCode)422, (await admin.Client.PatchAsync($"/api/v1/communities/{id}/members/{memberMembership}/role", new { role = "OWNER" })).Status);
        Assert.Equal("CANNOT_ACT_ON_SELF", (await admin.Client.PatchAsync($"/api/v1/communities/{id}/members/{adminMembership}/role", new { role = "MEMBER" })).Code);

        // Admin can promote and demote others.
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.PatchAsync($"/api/v1/communities/{id}/members/{memberMembership}/role", new { role = "ADMIN" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.PatchAsync($"/api/v1/communities/{id}/members/{memberMembership}/role", new { role = "MEMBER" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await member.Client.GetAsync($"/api/v1/communities/{id}/map")).Status);
        Assert.Equal("ADMIN_REQUIRED", (await member.Client.GetAsync($"/api/v1/communities/{id}/join-requests")).Code);
    }

    [Fact]
    public async Task Ownership_transfer_is_atomic_and_keeps_exactly_one_owner()
    {
        var owner = await _s.RegisterAsync("First Owner");
        var id = await _s.CreateCommunityAsync(owner);
        var (heir, heirMembership) = await _s.AddMemberAsync(owner, id, "Heir");

        var transfer = await owner.Client.PostAsync($"/api/v1/communities/{id}/ownership/transfer", new { membershipId = heirMembership });
        Assert.Equal(HttpStatusCode.OK, transfer.Status);

        var members = (await heir.Client.GetAsync($"/api/v1/communities/{id}/members"))["members"].EnumerateArray().ToList();
        var owners = members.Where(m => m.GetProperty("role").GetString() == "OWNER").ToList();
        Assert.Single(owners);
        Assert.Equal(heir.Id, owners[0].GetProperty("userId").GetGuid());
        Assert.Equal("ADMIN", members.Single(m => m.GetProperty("userId").GetGuid() == owner.Id).GetProperty("role").GetString());

        var detail = await heir.Client.GetAsync($"/api/v1/communities/{id}");
        Assert.Equal(heir.Id, detail["community"].GetProperty("ownerUserId").GetGuid());
        Assert.Equal("OWNER", detail["community"].GetProperty("role").GetString());

        // The former owner lost owner-only powers but can now leave.
        Assert.Equal("OWNER_REQUIRED", (await owner.Client.PostAsync($"/api/v1/communities/{id}/ownership/transfer", new { membershipId = heirMembership })).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.PostAsync($"/api/v1/communities/{id}/leave")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync($"/api/v1/communities/{id}/map")).Status);
    }

    [Fact]
    public async Task Owner_cannot_leave_and_parked_members_must_check_out_first()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var (member, _) = await _s.AddMemberAsync(owner, community.Id);

        var ownerLeave = await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/leave");
        Assert.Equal(HttpStatusCode.Conflict, ownerLeave.Status);
        Assert.Equal("LAST_OWNER_CANNOT_LEAVE", ownerLeave.Code);

        Assert.Equal(HttpStatusCode.Created, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-in"))).Status);
        var parkedLeave = await member.Client.PostAsync($"/api/v1/communities/{community.Id}/leave");
        Assert.Equal(HttpStatusCode.Conflict, parkedLeave.Status);
        Assert.Equal("ACTIVE_OCCUPANCY_EXISTS", parkedLeave.Code);

        Assert.Equal(HttpStatusCode.OK, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-out"))).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await member.Client.PostAsync($"/api/v1/communities/{community.Id}/leave")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await member.Client.GetAsync($"/api/v1/communities/{community.Id}/map")).Status);
    }

    [Fact]
    public async Task Removing_a_parked_member_releases_the_spot_atomically_and_revokes_access()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 3);
        var (member, membershipId) = await _s.AddMemberAsync(owner, community.Id);
        var slot = community.Slots["S-02"];
        Assert.Equal(HttpStatusCode.Created, (await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"))).Status);

        var remove = await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/members/{membershipId}/remove", new { reason = "Moved out" });
        Assert.Equal(HttpStatusCode.OK, remove.Status);
        Assert.Equal(slot, remove["releasedSlotId"].GetGuid());

        var cell = Scenario.Cell(await Scenario.MapAsync(owner, community.Id), "S-02");
        Assert.Equal("AVAILABLE", cell.GetProperty("status").GetString());
        Assert.False(cell.TryGetProperty("occupant", out _));

        var history = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/history?userId={member.Id}");
        var occupancy = history["items"].EnumerateArray().Single();
        Assert.Equal("MEMBER_REMOVAL", occupancy.GetProperty("checkoutType").GetString());
        Assert.Equal(JsonValueKind.String, occupancy.GetProperty("checkedOutAt").ValueKind);

        Assert.Equal("COMMUNITY_NOT_FOUND", (await member.Client.GetAsync($"/api/v1/communities/{community.Id}/map")).Code);
        Assert.Equal("COMMUNITY_NOT_FOUND", (await member.Client.PostAsync(Scenario.SlotPath(community.Id, slot, "check-in"))).Code);
        Assert.Empty((await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/occupancies/active"))["occupancies"].EnumerateArray());

        // Removed (not banned) users may ask to rejoin.
        Assert.Equal(HttpStatusCode.Created, (await member.Client.PostAsync($"/api/v1/communities/{community.Id}/join-requests")).Status);
    }

    [Fact]
    public async Task Admin_cannot_remove_themselves_and_audit_log_is_admin_only()
    {
        var owner = await _s.RegisterAsync();
        var community = await _s.CommunityWithSlotsAsync(owner, 2);
        var (member, membershipId) = await _s.AddMemberAsync(owner, community.Id);
        await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-in"));
        await member.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-01"], "check-out"));
        await owner.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-02"], "force-check-in"), new { userId = member.Id });
        await owner.Client.PostAsync(Scenario.SlotPath(community.Id, community.Slots["S-02"], "force-check-out"));

        var ownerMembership = (await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/members"))["members"].EnumerateArray()
            .Single(m => m.GetProperty("isMe").GetBoolean()).GetProperty("membershipId").GetGuid();
        Assert.Equal("CANNOT_ACT_ON_SELF", (await owner.Client.PostAsync($"/api/v1/communities/{community.Id}/members/{ownerMembership}/ban")).Code);

        var audit = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/audit?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, audit.Status);
        var actions = audit["items"].EnumerateArray().Select(a => a.GetProperty("action").GetString()).ToHashSet();
        foreach (var expected in new[] { "COMMUNITY_CREATED", "LAYOUT_UPDATED", "JOIN_REQUESTED", "JOIN_APPROVED", "CHECK_IN", "CHECK_OUT", "FORCE_CHECK_IN", "FORCE_CHECK_OUT" })
        {
            Assert.Contains(expected, actions);
        }
        var forced = audit["items"].EnumerateArray().First(a => a.GetProperty("action").GetString() == "FORCE_CHECK_IN");
        Assert.Equal(owner.Id, forced.GetProperty("actorUserId").GetGuid());
        Assert.Equal(member.Id, forced.GetProperty("targetUserId").GetGuid());
        Assert.Equal("S-02", forced.GetProperty("targetSlotName").GetString());

        var filtered = await owner.Client.GetAsync($"/api/v1/communities/{community.Id}/audit?action=check_in");
        Assert.All(filtered["items"].EnumerateArray(), a => Assert.Equal("CHECK_IN", a.GetProperty("action").GetString()));

        var forbidden = await member.Client.GetAsync($"/api/v1/communities/{community.Id}/audit");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.Status);
        Assert.Equal("ADMIN_REQUIRED", forbidden.Code);
        _ = membershipId;
    }
}
