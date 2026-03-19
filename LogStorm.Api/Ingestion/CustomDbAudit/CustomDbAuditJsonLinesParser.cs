using System.Runtime.CompilerServices;
using System.Text.Json;

namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditJsonLinesParser
{
    public async IAsyncEnumerable<CustomDbAuditIngestionBatch> ParseBatchesAsync(
        Stream body,
        int maxBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var effectiveBatchSize = Math.Max(1, maxBatchSize);
        var documents = new List<JsonDocument>(effectiveBatchSize);
        var rejected = 0;
        var rejectedPayloads = new List<string>();

        using var reader = new StreamReader(body, leaveOpen: true);

        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var document = JsonDocument.Parse(line);
                documents.Add(document);
            }
            catch (JsonException)
            {
                rejected += 1;
                rejectedPayloads.Add(line);
            }

            if (documents.Count >= effectiveBatchSize)
            {
                yield return new CustomDbAuditIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
                documents = new List<JsonDocument>(effectiveBatchSize);
                rejected = 0;
                rejectedPayloads = new List<string>();
            }
        }

        if (documents.Count > 0 || rejected > 0)
        {
            yield return new CustomDbAuditIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
        }
    }
}

public sealed record CustomDbAuditIngestionBatch(
    IReadOnlyList<JsonDocument> Documents,
    int Accepted,
    int Rejected,
    IReadOnlyList<string> RejectedPayloads);
