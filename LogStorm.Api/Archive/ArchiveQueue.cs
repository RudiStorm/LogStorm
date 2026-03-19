using System.Threading.Channels;
using LogAuditExplorer.App.Domain;

namespace LogAuditExplorer.App.Archive;

public sealed class ArchiveQueue
{
    private const int DefaultQueueCapacity = 1_000;
    private readonly Channel<Event> _channel;

    public ArchiveQueue()
    {
        var channelOptions = new BoundedChannelOptions(DefaultQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait
        };

        _channel = Channel.CreateBounded<Event>(channelOptions);
    }

    public ValueTask EnqueueAsync(Event @event, CancellationToken cancellationToken)
        => _channel.Writer.WriteAsync(@event, cancellationToken);

    public async Task EnqueueAsync(IEnumerable<Event> events, CancellationToken cancellationToken)
    {
        foreach (var @event in events)
        {
            await _channel.Writer.WriteAsync(@event, cancellationToken);
        }
    }

    public ValueTask<Event> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
