using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;

namespace NeighborParking.Api.Realtime;

/// <summary>
/// Accepts realtime commands from request handlers after their transaction commits. The bounded
/// channel applies backpressure (callers wait) instead of silently dropping events, and a single
/// reader preserves order, so an ACCESS_REVOKED always follows the events that preceded it.
/// </summary>
public sealed class RealtimePublisher
{
    private readonly Channel<RealtimeCommand> _channel = Channel.CreateBounded<RealtimeCommand>(new BoundedChannelOptions(10_000)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = false,
    });

    internal ChannelReader<RealtimeCommand> Reader => _channel.Reader;

    public ValueTask PublishAsync(RealtimeCommand command) => _channel.Writer.WriteAsync(command, CancellationToken.None);

    public async ValueTask PublishAsync(IEnumerable<RealtimeCommand> commands)
    {
        foreach (var command in commands) await PublishAsync(command);
    }

    internal void Complete() => _channel.Writer.TryComplete();
}

public sealed class RealtimeDispatcher(
    RealtimePublisher publisher,
    ConnectionRegistry registry,
    IHubContext<ParkingHub, IParkingClient> hub,
    ILogger<RealtimeDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var command in publisher.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await DispatchAsync(command);
                }
#pragma warning disable CA1031 // one failed delivery must never stop the dispatcher
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    logger.LogWarning(ex, "Realtime delivery failed for {Command}", command.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // graceful shutdown
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        publisher.Complete();
        await base.StopAsync(cancellationToken);
    }

    private async Task DispatchAsync(RealtimeCommand command)
    {
        switch (command)
        {
            case CommunityBroadcast broadcast:
                await hub.Clients.Group(ParkingHub.CommunityGroup(broadcast.CommunityId)).Event(broadcast.Event);
                break;

            case UserMessage message:
                await hub.Clients.Group(ParkingHub.UserGroup(message.UserId)).Event(message.Event);
                break;

            case RevokeCommunityAccess revoke:
            {
                var evt = new RealtimeEvent
                {
                    Type = RealtimeEventTypes.AccessRevoked,
                    CommunityId = revoke.CommunityId,
                    Data = new { reason = revoke.Reason },
                };
                foreach (var connectionId in registry.TakeSubscriptions(revoke.UserId, revoke.CommunityId))
                {
                    await hub.Groups.RemoveFromGroupAsync(connectionId, ParkingHub.CommunityGroup(revoke.CommunityId));
                }
                // Every connection of the user learns about it (dashboard tabs included).
                await hub.Clients.Group(ParkingHub.UserGroup(revoke.UserId)).Event(evt);
                break;
            }

            case DisconnectSessions disconnect:
                foreach (var context in registry.ConnectionsForSessions(disconnect.SessionIds))
                {
                    await hub.Clients.Client(context.ConnectionId).Event(new RealtimeEvent { Type = RealtimeEventTypes.SessionRevoked });
                    context.Abort();
                }
                break;
        }
    }
}
