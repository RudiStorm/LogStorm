using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using LogAuditExplorer.App.Domain;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogAuditExplorer.App.Archive;

public sealed class ArchiveWriterService : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new();
    private readonly ArchiveQueue _queue;
    private readonly ArchiveOptions _options;
    private readonly ILogger<ArchiveWriterService> _logger;
    private StreamWriter? _writer;
    private string? _currentPath;

    public ArchiveWriterService(
        ArchiveQueue queue,
        IOptions<ArchiveOptions> options,
        ILogger<ArchiveWriterService> logger)
    {
        _queue = queue;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var @event = await _queue.DequeueAsync(stoppingToken);
                await WriteEventAsync(@event, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to archive event.");
            }
        }

        await CloseWriterAsync();
    }

    private async Task WriteEventAsync(Event @event, CancellationToken cancellationToken)
    {
        var bucket = GetBucketStart(@event.Timestamp);
        var path = BuildArchivePath(bucket, @event);

        if (!string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase))
        {
            await RotateAsync(path);
        }

        if (_writer is null)
        {
            _logger.LogWarning("Archive writer unavailable; dropping event.");
            return;
        }

        var payload = JsonSerializer.Serialize(@event, SerializerOptions);
        await _writer.WriteLineAsync(payload.AsMemory(), cancellationToken);
    }

    private DateTimeOffset GetBucketStart(DateTimeOffset timestamp)
    {
        var rotation = _options.RotationMinutes;
        if (rotation <= 0)
        {
            rotation = ArchiveOptions.DefaultRotationMinutes;
        }

        var utc = timestamp.ToUniversalTime();
        var totalMinutes = (int)utc.TimeOfDay.TotalMinutes;
        var bucketMinutes = totalMinutes / rotation * rotation;
        var bucket = utc.Date.AddMinutes(bucketMinutes);
        return new DateTimeOffset(bucket, TimeSpan.Zero);
    }

    private string BuildArchivePath(DateTimeOffset bucket, Event @event)
    {
        var basePath = string.IsNullOrWhiteSpace(_options.Path)
            ? ArchiveOptions.DefaultPath
            : _options.Path;

        var extension = GetExtension();
        var env = SanitizeSegment(@event.Env);
        var service = SanitizeSegment(@event.Service);
        var kind = SanitizeSegment(@event.Kind);

        return Path.Combine(
            basePath,
            env,
            service,
            bucket.ToString("yyyy", CultureInfo.InvariantCulture),
            bucket.ToString("MM", CultureInfo.InvariantCulture),
            bucket.ToString("dd", CultureInfo.InvariantCulture),
            kind,
            $"{bucket.ToString("HHmm", CultureInfo.InvariantCulture)}{extension}");
    }

    private static string SanitizeSegment(string? segment)
    {
        const string fallback = "unknown";
        var value = string.IsNullOrWhiteSpace(segment) ? fallback : segment.Trim();
        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);

        foreach (var ch in value)
        {
            if (Array.IndexOf(invalidChars, ch) >= 0)
            {
                continue;
            }

            builder.Append(ch);
        }

        var sanitized = builder.ToString();
        return string.IsNullOrWhiteSpace(sanitized) ? fallback : sanitized;
    }

    private string GetExtension()
    {
        var format = NormalizeFormat(_options.Format);
        return format == "ndjson.gz" ? ".ndjson.gz" : ".ndjson";
    }

    private string NormalizeFormat(string? format)
    {
        var normalized = (format ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is "ndjson" or "ndjson.gz")
        {
            return normalized;
        }

        _logger.LogWarning("Unknown archive format '{ArchiveFormat}', defaulting to ndjson.", format);
        return ArchiveOptions.DefaultFormat;
    }

    private async Task RotateAsync(string path)
    {
        await CloseWriterAsync();

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
            Stream target = stream;

            if (NormalizeFormat(_options.Format) == "ndjson.gz")
            {
                target = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: false);
            }

            _writer = new StreamWriter(target, new UTF8Encoding(false));
            _currentPath = path;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open archive writer for {ArchivePath}.", path);
            await CloseWriterAsync();
        }
    }

    private async Task CloseWriterAsync()
    {
        if (_writer is null)
        {
            _currentPath = null;
            return;
        }

        try
        {
            await _writer.FlushAsync();
            await _writer.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to flush archive writer.");
        }
        finally
        {
            _writer = null;
            _currentPath = null;
        }
    }
}
