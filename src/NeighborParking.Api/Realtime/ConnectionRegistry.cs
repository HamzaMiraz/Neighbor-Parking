using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace NeighborParking.Api.Realtime;

/// <summary>
/// Tracks live hub connections by user, session and subscribed community so that access can be
/// revoked immediately (member removal, ban, leave, logout). Thread-safe; one instance per process.
/// </summary>
public sealed class ConnectionRegistry
{
    private sealed class Entry(Guid userId, Guid sessionId, HubCallerContext context)
    {
        public Guid UserId { get; } = userId;
        public Guid SessionId { get; } = sessionId;
        public HubCallerContext Context { get; } = context;
        public ConcurrentDictionary<Guid, byte> Communities { get; } = new();
    }

    private readonly ConcurrentDictionary<string, Entry> _connections = new(StringComparer.Ordinal);

    public int Count => _connections.Count;

    /// <summary>Communities that at least one open connection is watching right now.</summary>
    public HashSet<Guid> WatchedCommunities() =>
        _connections.Values.SelectMany(e => e.Communities.Keys).ToHashSet();

    public void Add(string connectionId, Guid userId, Guid sessionId, HubCallerContext context) =>
        _connections[connectionId] = new Entry(userId, sessionId, context);

    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

    public bool AddCommunity(string connectionId, Guid communityId) =>
        _connections.TryGetValue(connectionId, out var entry) && entry.Communities.TryAdd(communityId, 0);

    public void RemoveCommunity(string connectionId, Guid communityId)
    {
        if (_connections.TryGetValue(connectionId, out var entry)) entry.Communities.TryRemove(communityId, out _);
    }

    public bool IsSubscribed(string connectionId, Guid communityId) =>
        _connections.TryGetValue(connectionId, out var entry) && entry.Communities.ContainsKey(communityId);

    /// <summary>Connections of <paramref name="userId"/> subscribed to <paramref name="communityId"/>; their subscription is removed.</summary>
    public List<string> TakeSubscriptions(Guid userId, Guid communityId)
    {
        var result = new List<string>();
        foreach (var (connectionId, entry) in _connections)
        {
            if (entry.UserId == userId && entry.Communities.TryRemove(communityId, out _))
            {
                result.Add(connectionId);
            }
        }
        return result;
    }

    public List<HubCallerContext> ConnectionsForSessions(IReadOnlyCollection<Guid> sessionIds) =>
        _connections.Values.Where(e => sessionIds.Contains(e.SessionId)).Select(e => e.Context).ToList();
}
