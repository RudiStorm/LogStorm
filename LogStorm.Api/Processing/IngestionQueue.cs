using System.Threading.Channels;
using LogStorm.Api.Ingestion;
using Microsoft.Extensions.Options;

namespace LogStorm.Api.Processing;

public sealed class IngestionQueue
{
    private readonly Channel<SerilogIngestionBatch> _channel;

    public IngestionQueue(IOptions<IngestionOptions> options)
    {
        var capacity = options.Value.QueueCapacity;
        if (capacity <= 0)
        {
            capacity = IngestionOptions.DefaultQueueCapacity;
        }

        var channelOptions = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait
        };

        _channel = Channel.CreateBounded<SerilogIngestionBatch>(channelOptions);
    }

    public ValueTask EnqueueAsync(SerilogIngestionBatch batch, CancellationToken cancellationToken)
        => _channel.Writer.WriteAsync(batch, cancellationToken);

    public ValueTask<SerilogIngestionBatch> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
