using System.Runtime.CompilerServices;
using System.Text.Json;

namespace LogStorm.Api.Ingestion;

public sealed class SerilogNdjsonParser
{
    private const string ClefContentType = "application/vnd.serilog.clef";

    public async IAsyncEnumerable<SerilogIngestionBatch> ParseBatchesAsync(
        Stream body,
        string? contentType,
        int maxBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var effectiveBatchSize = Math.Max(1, maxBatchSize);
        var (stream, format) = await DetectFormatAsync(body, contentType, cancellationToken);

        if (format == SerilogPayloadFormat.JsonArray)
        {
            await foreach (var batch in ParseJsonArrayBatchesAsync(stream, effectiveBatchSize, cancellationToken))
            {
                yield return batch;
            }
        }
        else
        {
            await foreach (var batch in ParseNdjsonBatchesAsync(stream, effectiveBatchSize, cancellationToken))
            {
                yield return batch;
            }
        }
    }

    private static bool IsClefContentType(string? contentType)
    {
        return contentType?.Contains(ClefContentType, StringComparison.OrdinalIgnoreCase) ?? false;
    }

    private static async Task<(Stream Stream, SerilogPayloadFormat Format)> DetectFormatAsync(
        Stream body,
        string? contentType,
        CancellationToken cancellationToken)
    {
        if (IsClefContentType(contentType))
        {
            return (body, SerilogPayloadFormat.Ndjson);
        }

        var (stream, firstNonWhitespace) = await ReadFirstNonWhitespaceAsync(body, cancellationToken);
        if (!firstNonWhitespace.HasValue)
        {
            return (stream, SerilogPayloadFormat.Ndjson);
        }

        var format = firstNonWhitespace == (byte)'['
            ? SerilogPayloadFormat.JsonArray
            : SerilogPayloadFormat.Ndjson;

        return (stream, format);
    }

    private static async Task<(Stream Stream, byte? FirstNonWhitespace)> ReadFirstNonWhitespaceAsync(
        Stream body,
        CancellationToken cancellationToken)
    {
        var prefix = new List<byte>();
        var buffer = new byte[1];

        while (true)
        {
            var read = await body.ReadAsync(buffer.AsMemory(0, 1), cancellationToken);
            if (read == 0)
            {
                return (prefix.Count > 0 ? new PrefixStream(prefix.ToArray(), body) : body, null);
            }

            var value = buffer[0];
            prefix.Add(value);

            if (!char.IsWhiteSpace((char)value))
            {
                return (new PrefixStream(prefix.ToArray(), body), value);
            }
        }
    }

    private static async IAsyncEnumerable<SerilogIngestionBatch> ParseNdjsonBatchesAsync(
        Stream body,
        int maxBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var documents = new List<JsonDocument>(maxBatchSize);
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

            if (documents.Count >= maxBatchSize)
            {
                yield return new SerilogIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
                documents = new List<JsonDocument>(maxBatchSize);
                rejected = 0;
                rejectedPayloads = new List<string>();
            }
        }

        if (documents.Count > 0 || rejected > 0)
        {
            yield return new SerilogIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
        }
    }

    private static async IAsyncEnumerable<SerilogIngestionBatch> ParseJsonArrayBatchesAsync(
        Stream body,
        int maxBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        JsonDocument? payload = null;
        var parseFailed = false;
        var rejectedPayloads = new List<string>();
        var payloadText = string.Empty;

        try
        {
            using var reader = new StreamReader(body, leaveOpen: true);
            payloadText = await reader.ReadToEndAsync(cancellationToken);
            payload = JsonDocument.Parse(payloadText);
        }
        catch (JsonException)
        {
            parseFailed = true;
        }

        if (parseFailed || payload is null)
        {
            if (!string.IsNullOrWhiteSpace(payloadText))
            {
                rejectedPayloads.Add(payloadText);
            }

            yield return new SerilogIngestionBatch(Array.Empty<JsonDocument>(), 0, 1, rejectedPayloads);
            yield break;
        }

        if (payload.RootElement.ValueKind != JsonValueKind.Array)
        {
            payload.Dispose();
            if (!string.IsNullOrWhiteSpace(payloadText))
            {
                rejectedPayloads.Add(payloadText);
            }

            yield return new SerilogIngestionBatch(Array.Empty<JsonDocument>(), 0, 1, rejectedPayloads);
            yield break;
        }

        var documents = new List<JsonDocument>(maxBatchSize);
        var rejected = 0;

        foreach (var element in payload.RootElement.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var rawElement = element.GetRawText();
                var document = JsonDocument.Parse(rawElement);
                documents.Add(document);
            }
            catch (JsonException)
            {
                rejected += 1;
                rejectedPayloads.Add(element.GetRawText());
            }

            if (documents.Count >= maxBatchSize)
            {
                yield return new SerilogIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
                documents = new List<JsonDocument>(maxBatchSize);
                rejected = 0;
                rejectedPayloads = new List<string>();
            }
        }

        payload.Dispose();

        if (documents.Count > 0 || rejected > 0)
        {
            yield return new SerilogIngestionBatch(documents, documents.Count, rejected, rejectedPayloads);
        }
    }

    private enum SerilogPayloadFormat
    {
        Ndjson,
        JsonArray
    }

    private sealed class PrefixStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly Stream _inner;
        private int _offset;

        public PrefixStream(byte[] prefix, Stream inner)
        {
            _prefix = prefix;
            _inner = inner;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset >= _prefix.Length)
            {
                return _inner.Read(buffer, offset, count);
            }

            var available = _prefix.Length - _offset;
            var toCopy = Math.Min(count, available);
            Array.Copy(_prefix, _offset, buffer, offset, toCopy);
            _offset += toCopy;

            if (toCopy == count)
            {
                return toCopy;
            }

            var read = _inner.Read(buffer, offset + toCopy, count - toCopy);
            return toCopy + read;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_offset >= _prefix.Length)
            {
                return await _inner.ReadAsync(buffer, cancellationToken);
            }

            var available = _prefix.Length - _offset;
            var toCopy = Math.Min(buffer.Length, available);
            _prefix.AsMemory(_offset, toCopy).CopyTo(buffer);
            _offset += toCopy;

            if (toCopy == buffer.Length)
            {
                return toCopy;
            }

            var read = await _inner.ReadAsync(buffer[toCopy..], cancellationToken);
            return toCopy + read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

public sealed record SerilogIngestionBatch(
    IReadOnlyList<JsonDocument> Documents,
    int Accepted,
    int Rejected,
    IReadOnlyList<string> RejectedPayloads);
