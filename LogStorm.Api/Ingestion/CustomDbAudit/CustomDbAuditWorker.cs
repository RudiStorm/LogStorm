using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using LogAuditExplorer.App.Archive;
using LogAuditExplorer.App.Domain;
using LogAuditExplorer.App.Infrastructure.Storage;
using LogAuditExplorer.App.Ingestion;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditWorker : BackgroundService
{
    private const string IngestionSource = "custom_db_audit";
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    private readonly CustomDbAuditOptions _options;
    private readonly IngestionOptions _ingestionOptions;
    private readonly CustomDbAuditCheckpointStore _checkpointStore;
    private readonly CustomDbAuditJsonLinesParser _parser;
    private readonly CustomDbAuditMapper _mapper;
    private readonly IEventStore _eventStore;
    private readonly ArchiveQueue _archiveQueue;
    private readonly IngestionHealthStore _healthStore;
    private readonly IngestionQuarantineStore _quarantineStore;
    private readonly ILogger<CustomDbAuditWorker> _logger;

    public CustomDbAuditWorker(
        IOptions<CustomDbAuditOptions> options,
        IOptions<IngestionOptions> ingestionOptions,
        CustomDbAuditCheckpointStore checkpointStore,
        CustomDbAuditJsonLinesParser parser,
        CustomDbAuditMapper mapper,
        IEventStore eventStore,
        ArchiveQueue archiveQueue,
        IngestionHealthStore healthStore,
        IngestionQuarantineStore quarantineStore,
        ILogger<CustomDbAuditWorker> logger)
    {
        _options = options.Value;
        _ingestionOptions = ingestionOptions.Value;
        _checkpointStore = checkpointStore;
        _parser = parser;
        _mapper = mapper;
        _eventStore = eventStore;
        _archiveQueue = archiveQueue;
        _healthStore = healthStore;
        _quarantineStore = quarantineStore;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Custom DB audit ingestion is disabled.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.ConnectionString) || string.IsNullOrWhiteSpace(_options.Container))
        {
            _logger.LogWarning("Custom DB audit ingestion missing blob connection info.");
            return;
        }

        var pollSeconds = _options.PollSeconds > 0
            ? _options.PollSeconds
            : CustomDbAuditOptions.DefaultPollSeconds;

        var containerClient = new BlobContainerClient(_options.ConnectionString, _options.Container);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(containerClient, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to poll custom DB audit blobs.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task PollOnceAsync(BlobContainerClient containerClient, CancellationToken stoppingToken)
    {
        var lastCheckpoint = await _checkpointStore.LoadLastBlobNameAsync(stoppingToken);
        var blobs = await GetOrderedBlobsAsync(containerClient, stoppingToken);

        foreach (var blob in blobs)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (!IsAfterCheckpoint(blob.Name, lastCheckpoint))
            {
                continue;
            }

            if (IsTooNew(blob, out var lastModified))
            {
                _logger.LogInformation(
                    "Skipping custom DB audit blob {BlobName} because it is newer than min age {MinAgeMinutes} (last modified {LastModified}).",
                    blob.Name,
                    _options.MinBlobAgeMinutes,
                    lastModified);
                continue;
            }

            var result = await ProcessBlobAsync(containerClient, blob, stoppingToken);
            if (result == BlobProcessResult.Success)
            {
                lastCheckpoint = blob.Name;
                await _checkpointStore.SaveLastBlobNameAsync(lastCheckpoint, stoppingToken);
            }
            else if (result == BlobProcessResult.Failed)
            {
                break;
            }
        }
    }

    private async Task<BlobProcessResult> ProcessBlobAsync(
        BlobContainerClient containerClient,
        BlobItem blob,
        CancellationToken stoppingToken)
    {
        var blobClient = containerClient.GetBlobClient(blob.Name);
        var leaseClient = blobClient.GetBlobLeaseClient();
        var tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jsonl");
        string? leaseId = null;

        try
        {
            try
            {
                var lease = await leaseClient.AcquireAsync(LeaseDuration, cancellationToken: stoppingToken);
                leaseId = lease.Value.LeaseId;
            }
            catch (RequestFailedException ex) when (ex.Status == 409)
            {
                _logger.LogInformation("Skipping custom DB audit blob {BlobName} because lease is held.", blob.Name);
                return BlobProcessResult.Skipped;
            }

            await blobClient.DownloadToAsync(tempPath, stoppingToken);

            var effectiveBatchSize = _ingestionOptions.MaxBatchSize > 0
                ? _ingestionOptions.MaxBatchSize
                : IngestionOptions.DefaultMaxBatchSize;

            var parseRejected = 0;
            var mappingRejected = 0;

            await using var stream = File.OpenRead(tempPath);
            await foreach (var batch in _parser.ParseBatchesAsync(stream, effectiveBatchSize, stoppingToken))
            {
                if (batch.RejectedPayloads.Count > 0)
                {
                    foreach (var payload in batch.RejectedPayloads)
                    {
                        await _quarantineStore.AddAsync(
                            IngestionSource,
                            JsonSerializer.Serialize(new { blob = blob.Name, payload }),
                            "ParseFailed",
                            stoppingToken);
                    }
                }

                parseRejected += batch.Rejected;

                var events = new List<Event>(batch.Accepted);
                foreach (var document in batch.Documents)
                {
                    try
                    {
                        events.Add(_mapper.Map(document.RootElement, _options));
                    }
                    catch (Exception ex)
                    {
                        mappingRejected += 1;
                        var rawPayload = document.RootElement.GetRawText();
                        await _quarantineStore.AddAsync(
                            IngestionSource,
                            JsonSerializer.Serialize(new { blob = blob.Name, payload = rawPayload }),
                            string.IsNullOrWhiteSpace(ex.Message) ? "MappingFailed" : ex.Message,
                            stoppingToken);
                    }
                    finally
                    {
                        document.Dispose();
                    }
                }

                if (events.Count > 0)
                {
                    await _eventStore.AddRangeAsync(events, stoppingToken);
                    await _healthStore.RecordSuccess(IngestionSource, events.Count, DateTimeOffset.UtcNow, stoppingToken);

                    try
                    {
                        await _archiveQueue.EnqueueAsync(events, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        await RecordBlobErrorAsync(blob.Name, "ArchiveEnqueueFailed", ex, stoppingToken);
                    }
                }
            }

            var totalRejected = parseRejected + mappingRejected;
            if (totalRejected > 0)
            {
                await _healthStore.RecordError(IngestionSource, DateTimeOffset.UtcNow, stoppingToken);
                _logger.LogWarning(
                    "Custom DB audit ingestion dropped {RejectedCount} events (parse={ParseRejected}, map={MapRejected}) for source {IngestionSource} on blob {BlobName}.",
                    totalRejected,
                    parseRejected,
                    mappingRejected,
                    IngestionSource,
                    blob.Name);
            }

            if (!string.IsNullOrWhiteSpace(_options.RawArchivePath))
            {
                var archivePath = BuildRawArchivePath(blob.Name);
                var archiveDirectory = Path.GetDirectoryName(archivePath);
                if (!string.IsNullOrWhiteSpace(archiveDirectory))
                {
                    Directory.CreateDirectory(archiveDirectory);
                }

                File.Copy(tempPath, archivePath, overwrite: true);
            }
            else
            {
                _logger.LogWarning(
                    "Custom DB audit raw archive path not configured; skipping raw archive copy for blob {BlobName}.",
                    blob.Name);
            }

            if (_options.DeleteAfterIngest)
            {
                try
                {
                    var conditions = new BlobRequestConditions { LeaseId = leaseId };
                    await blobClient.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, conditions, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to delete custom DB audit blob {BlobName} after ingestion.", blob.Name);
                }
            }

            return BlobProcessResult.Success;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return BlobProcessResult.Failed;
        }
        catch (Exception ex)
        {
            await RecordBlobErrorAsync(blob.Name, "BlobProcessingFailed", ex, stoppingToken);
            return BlobProcessResult.Failed;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete temp custom DB audit file {TempPath}.", tempPath);
            }

            if (!string.IsNullOrWhiteSpace(leaseId))
            {
                try
                {
                    await leaseClient.ReleaseAsync(cancellationToken: stoppingToken);
                }
                catch (RequestFailedException ex)
                {
                    _logger.LogWarning(ex, "Failed to release lease for custom DB audit blob {BlobName}.", blob.Name);
                }
            }
        }
    }

    private static async Task<List<BlobItem>> GetOrderedBlobsAsync(
        BlobContainerClient containerClient,
        CancellationToken stoppingToken)
    {
        var blobs = new List<BlobItem>();

        await foreach (var blob in containerClient.GetBlobsAsync(cancellationToken: stoppingToken))
        {
            blobs.Add(blob);
        }

        blobs.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        return blobs;
    }

    private static bool IsAfterCheckpoint(string blobName, string? checkpoint)
    {
        if (string.IsNullOrWhiteSpace(checkpoint))
        {
            return true;
        }

        return string.CompareOrdinal(blobName, checkpoint) > 0;
    }

    private bool IsTooNew(BlobItem blob, out DateTimeOffset? lastModified)
    {
        lastModified = blob.Properties.LastModified ?? blob.Properties.CreatedOn;
        if (!lastModified.HasValue)
        {
            return false;
        }

        if (_options.MinBlobAgeMinutes <= 0)
        {
            return false;
        }

        var minAge = TimeSpan.FromMinutes(_options.MinBlobAgeMinutes);
        return DateTimeOffset.UtcNow - lastModified.Value < minAge;
    }

    private string BuildRawArchivePath(string blobName)
    {
        var relativePath = blobName.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(_options.RawArchivePath, relativePath);
    }

    private async Task RecordBlobErrorAsync(
        string blobName,
        string error,
        Exception? exception,
        CancellationToken stoppingToken)
    {
        await _healthStore.RecordError(IngestionSource, DateTimeOffset.UtcNow, stoppingToken);

        var payload = JsonSerializer.Serialize(new
        {
            blob = blobName,
            error = exception?.Message ?? error
        });

        await _quarantineStore.AddAsync(
            IngestionSource,
            payload,
            exception?.Message ?? error,
            stoppingToken);

        if (exception is null)
        {
            _logger.LogError(
                "Custom DB audit ingestion error for source {IngestionSource} on blob {BlobName}: {Error}.",
                IngestionSource,
                blobName,
                error);
        }
        else
        {
            _logger.LogError(
                exception,
                "Custom DB audit ingestion error for source {IngestionSource} on blob {BlobName}: {Error}.",
                IngestionSource,
                blobName,
                error);
        }
    }

    private enum BlobProcessResult
    {
        Success,
        Skipped,
        Failed
    }
}
