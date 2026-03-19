using System.Text.Json;
using Microsoft.Extensions.Options;

namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditCheckpointStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly CustomDbAuditOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CustomDbAuditCheckpointStore(IOptions<CustomDbAuditOptions> options)
    {
        _options = options.Value;
    }

    public async Task<string?> LoadLastBlobNameAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var path = _options.CheckpointPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            var state = await JsonSerializer.DeserializeAsync<CheckpointState>(stream, SerializerOptions, cancellationToken);
            return state?.LastBlobName;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveLastBlobNameAsync(string? blobName, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var path = _options.CheckpointPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            var state = new CheckpointState { LastBlobName = blobName };

            try
            {
                await using (var stream = File.Create(tempPath))
                {
                    await JsonSerializer.SerializeAsync(stream, state, SerializerOptions, cancellationToken);
                }

                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class CheckpointState
    {
        public string? LastBlobName { get; set; }
    }
}
