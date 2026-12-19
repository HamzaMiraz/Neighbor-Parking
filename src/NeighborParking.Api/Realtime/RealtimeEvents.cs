namespace NeighborParking.Api.Realtime;

public static class RealtimeEventTypes
{
    public const string SlotOccupied = "SLOT_OCCUPIED";
    public const string SlotReleased = "SLOT_RELEASED";
    public const string LayoutUpdated = "LAYOUT_UPDATED";
    public const string MembershipUpdated = "MEMBERSHIP_UPDATED";
    public const string CommunityUpdated = "COMMUNITY_UPDATED";
    public const string AccessRevoked = "ACCESS_REVOKED";
    public const string SessionRevoked = "SESSION_REVOKED";
}

/// <summary>
/// A notification sent to clients after a transaction commits. Payloads contain only data every
/// approved member may see (ids, status, occupant name and vehicle); clients fetch role-specific
/// detail through the authorized HTTP API.
/// </summary>
public sealed record RealtimeEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Type { get; init; }
    public Guid? CommunityId { get; init; }
    public Guid? SlotId { get; init; }

    /// <summary>The community map version after this change. Clients refetch the snapshot when they detect a gap.</summary>
    public long? MapVersion { get; init; }

    public object? Data { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

public sealed record OccupantSummary(Guid UserId, string FullName, string VehicleName, DateTime CheckedInAt, NeighborParking.Api.Domain.VehicleType VehicleType);

/// <summary>Work items processed in order by the dispatcher.</summary>
public abstract record RealtimeCommand;

/// <summary>Broadcast to every subscriber of a community.</summary>
public sealed record CommunityBroadcast(Guid CommunityId, RealtimeEvent Event) : RealtimeCommand;

/// <summary>Send to all connections of one user (dashboard updates, personal notices).</summary>
public sealed record UserMessage(Guid UserId, RealtimeEvent Event) : RealtimeCommand;

/// <summary>Remove a user's connections from a community and tell them access ended.</summary>
public sealed record RevokeCommunityAccess(Guid CommunityId, Guid UserId, string Reason) : RealtimeCommand;

/// <summary>Disconnect every connection opened with the given sessions (logout, revoked device).</summary>
public sealed record DisconnectSessions(IReadOnlyCollection<Guid> SessionIds) : RealtimeCommand;
