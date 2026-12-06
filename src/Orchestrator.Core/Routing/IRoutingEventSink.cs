using Orchestrator.Core.Contracts;

namespace Orchestrator.Core.Routing;

public interface IRoutingEventSink
{
    ValueTask PublishAsync(RoutingStreamEvent streamEvent, CancellationToken cancellationToken = default);
}

public sealed class NullRoutingEventSink : IRoutingEventSink
{
    public static readonly NullRoutingEventSink Instance = new();

    public ValueTask PublishAsync(RoutingStreamEvent streamEvent, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

public sealed class ChannelRoutingEventSink : IRoutingEventSink
{
    private readonly System.Threading.Channels.ChannelWriter<RoutingStreamEvent> _writer;

    public ChannelRoutingEventSink(System.Threading.Channels.ChannelWriter<RoutingStreamEvent> writer)
    {
        _writer = writer;
    }

    public async ValueTask PublishAsync(RoutingStreamEvent streamEvent, CancellationToken cancellationToken = default)
    {
        await _writer.WriteAsync(streamEvent, cancellationToken).ConfigureAwait(false);
    }
}
