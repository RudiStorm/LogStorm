using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using LogAuditExplorer.App.Archive;
using LogAuditExplorer.App.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogAuditExplorer.App.Ingestion.AzureSqlAudit;

public sealed class AzureSqlAuditWorker : BackgroundService
{
    private const string IngestionSource = "azure_sql_audit";
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    private readonly AzureSqlAuditOptions _options;
    private readonly CheckpointStore _checkpointStore;
    private readonly XelParser _parser;
    private readonly AuditMapper _mapper;
    private readonly IEventStore _eventStore;
    private readonly ArchiveQueue _archiveQueue;
    private readonly IngestionHealthStore _healthStore;
    private readonly IngestionQuarantineStore _quarantineStore;
    private readonly ILogger<AzureSqlAuditWorker> _logger;

    public AzureSqlAuditWorker(
        IOptions<AzureSqlAuditOptions> options,
        CheckpointStore checkpointStore,
        XelParser parser,
        AuditMapper mapper,
        IEventStore eventStore,
        ArchiveQueue archiveQueue,
        IngestionHealthStore healthStore,
        IngestionQuarantineStore quarantineStore,
        ILogger<AzureSqlAuditWorker> logger)
    {
        _options = options.Value;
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
            _logger.LogInformation("Azure SQL audit ingestion is disabled.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.ConnectionString) || string.IsNullOrWhiteSpace(_options.Container))
        {
            _logger.LogWarning("Azure SQL audit ingestion missing blob connection info.");
            return;
        }

        var pollSeconds = _options.PollSeconds > 0
            ? _options.PollSeconds
            : AzureSqlAuditOptions.DefaultPollSeconds;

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
                _logger.LogError(ex, "Failed to poll Azure SQL audit blobs.");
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
                    "Skipping audit blob {BlobName} because it is newer than min age {MinAgeMinutes} (last modified {LastModified}).",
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
        var tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xel");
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
                _logger.LogInformation("Skipping audit blob {BlobName} because lease is held.", blob.Name);
                return BlobProcessResult.Skipped;
            }

            await blobClient.DownloadToAsync(tempPath, stoppingToken);

            var records = _parser.Parse(tempPath);
            var events = records.Select(record => _mapper.Map(record, _options)).ToList();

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

            if (string.IsNullOrWhiteSpace(_options.RawArchivePath))
            {
                await RecordBlobErrorAsync(blob.Name, "RawArchivePathMissing", null, stoppingToken);
                return BlobProcessResult.Failed;
            }

            var archivePath = BuildRawArchivePath(blob.Name);
            var archiveDirectory = Path.GetDirectoryName(archivePath);
            if (!string.IsNullOrWhiteSpace(archiveDirectory))
            {
                Directory.CreateDirectory(archiveDirectory);
            }

            File.Copy(tempPath, archivePath, overwrite: true);

            if (_options.DeleteAfterIngest)
            {
                try
                {
                    var conditions = new BlobRequestConditions { LeaseId = leaseId };
                    await blobClient.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, conditions, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to delete audit blob {BlobName} after ingestion.", blob.Name);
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
                _logger.LogWarning(ex, "Failed to delete temp audit file {TempPath}.", tempPath);
            }

            if (!string.IsNullOrWhiteSpace(leaseId))
            {
                try
                {
                    await leaseClient.ReleaseAsync(cancellationToken: stoppingToken);
                }
                catch (RequestFailedException ex)
                {
                    _logger.LogWarning(ex, "Failed to release lease for audit blob {BlobName}.", blob.Name);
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

    private bool IsAfterCheckpoint(string blobName, string? checkpoint)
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
                "Azure SQL audit ingestion error for source {IngestionSource} on blob {BlobName}: {Error}.",
                IngestionSource,
                blobName,
                error);
        }
        else
        {
            _logger.LogError(
                exception,
                "Azure SQL audit ingestion error for source {IngestionSource} on blob {BlobName}: {Error}.",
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
