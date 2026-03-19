using LogStorm.Api.Archive;
using LogStorm.Api.Domain;
using LogStorm.Api.Ingestion;
using LogStorm.Api.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LogStorm.Api.Processing;
public sealed class LogIngestionWorker : BackgroundService
{
    private const string IngestionSource = "serilog_http";
    private readonly IngestionQueue _queue;
    private readonly SerilogEventNormalizer _normalizer;
    private readonly IEventStore _eventStore;
    private readonly ArchiveQueue _archiveQueue;
    private readonly IngestionHealthStore _healthStore;
    private readonly IngestionQuarantineStore _quarantineStore;
    private readonly ILogger<LogIngestionWorker> _logger;

    public LogIngestionWorker(
        IngestionQueue queue,
        SerilogEventNormalizer normalizer,
        IEventStore eventStore,
        ArchiveQueue archiveQueue,
        IngestionHealthStore healthStore,
        IngestionQuarantineStore quarantineStore,
        ILogger<LogIngestionWorker> logger)
    {
        _queue = queue;
        _normalizer = normalizer;
        _eventStore = eventStore;
        _archiveQueue = archiveQueue;
        _healthStore = healthStore;
        _quarantineStore = quarantineStore;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            SerilogIngestionBatch? batch = null;
            try
            {
                batch = await _queue.DequeueAsync(stoppingToken);
                var normalized = new List<Event>(batch.Accepted);
                var rejected = 0;

                if (batch.RejectedPayloads.Count > 0)
                {
                    foreach (var payload in batch.RejectedPayloads)
                    {
                        await _quarantineStore.AddAsync(
                            IngestionSource,
                            payload,
                            "ParseFailed",
                            stoppingToken);
                    }
                }

                foreach (var document in batch.Documents)
                {
                    try
                    {
                        if (_normalizer.TryNormalize(document, out var @event) && @event is not null)
                        {
                            normalized.Add(@event);
                        }
                        else
                        {
                            rejected += 1;
                            var payload = document.RootElement.GetRawText();
                            await _quarantineStore.AddAsync(
                                IngestionSource,
                                payload,
                                "NormalizationFailed",
                                stoppingToken);
                        }
                    }
                    finally
                    {
                        document.Dispose();
                    }
                }

                if (normalized.Count > 0)
                {
                    await _eventStore.AddRangeAsync(normalized, stoppingToken);
                    await _healthStore.RecordSuccess(IngestionSource, normalized.Count, DateTimeOffset.UtcNow, stoppingToken);

                    try
                    {
                        await _archiveQueue.EnqueueAsync(normalized, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to enqueue {EventCount} events for archiving.", normalized.Count);
                    }
                }

                var totalRejected = batch.Rejected + rejected;
                if (totalRejected > 0)
                {
                    await _healthStore.RecordError(IngestionSource, DateTimeOffset.UtcNow, stoppingToken);
                    _logger.LogWarning(
                        "Serilog ingestion dropped {RejectedCount} events (parse={ParseRejected}, normalize={NormalizeRejected}) for source {IngestionSource}.",
                        totalRejected,
                        batch.Rejected,
                        rejected,
                        IngestionSource);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                await _healthStore.RecordError(IngestionSource, DateTimeOffset.UtcNow, stoppingToken);
                _logger.LogError(ex, "Failed to process ingestion batch for source {IngestionSource}.", IngestionSource);
            }
        }
    }
}
