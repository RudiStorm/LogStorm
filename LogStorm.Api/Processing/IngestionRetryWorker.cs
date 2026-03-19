using System.Text.Json;
using LogStorm.Api.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using LogStorm.Api.Ingestion;

namespace LogStorm.Api.Processing;

public sealed class IngestionRetryWorker : BackgroundService
{
    private readonly IngestionOptions _options;
    private readonly IngestionQuarantineStore _quarantineStore;
    private readonly SerilogEventNormalizer _normalizer;
    private readonly IEventStore _eventStore;
    private readonly ILogger<IngestionRetryWorker> _logger;

    public IngestionRetryWorker(
        IOptions<IngestionOptions> options,
        IngestionQuarantineStore quarantineStore,
        SerilogEventNormalizer normalizer,
        IEventStore eventStore,
        ILogger<IngestionRetryWorker> logger)
    {
        _options = options.Value;
        _quarantineStore = quarantineStore;
        _normalizer = normalizer;
        _eventStore = eventStore;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = _options.QuarantineRetryIntervalSeconds > 0
            ? _options.QuarantineRetryIntervalSeconds
            : IngestionOptions.DefaultQuarantineRetryIntervalSeconds;
        var batchSize = _options.QuarantineRetryBatchSize > 0
            ? _options.QuarantineRetryBatchSize
            : IngestionOptions.DefaultQuarantineRetryBatchSize;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RetryPendingAsync(batchSize, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retry ingestion quarantine batch.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RetryPendingAsync(int batchSize, CancellationToken stoppingToken)
    {
        var pendingItems = await _quarantineStore.GetPendingAsync(batchSize, stoppingToken);
        if (pendingItems.Count == 0)
        {
            return;
        }

        foreach (var item in pendingItems)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await _quarantineStore.IncrementAttemptsAsync(item.Id, DateTimeOffset.UtcNow, stoppingToken);

            try
            {
                using var document = JsonDocument.Parse(item.Payload);
                if (_normalizer.TryNormalize(document, out var @event) && @event is not null)
                {
                    await _eventStore.AddRangeAsync(new[] { @event }, stoppingToken);
                    await _quarantineStore.MarkSucceededAsync(item.Id, stoppingToken);
                }
                else
                {
                    await _quarantineStore.MarkFailedAsync(item.Id, "NormalizationFailed", stoppingToken);
                }
            }
            catch (Exception ex)
            {
                await _quarantineStore.MarkFailedAsync(item.Id, ex.Message, stoppingToken);
            }
        }
    }
}
