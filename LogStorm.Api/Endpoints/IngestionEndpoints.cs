using System;
using System.Linq;
using LogStorm.Api.Ingestion;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LogStorm.Api.Endpoints;

public static class IngestionEndpoints
{
    public static IEndpointRouteBuilder MapIngestionEndpoints(
        this IEndpointRouteBuilder endpoints,
        IngestionOptions options)
    {
        var ingestPath = options.IngestPath;
        endpoints.MapPost(ingestPath, HandleAsync).AllowAnonymous();

        if (!ingestPath.StartsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            var apiPath = ingestPath.StartsWith("/", StringComparison.Ordinal)
                ? $"/api{ingestPath}"
                : $"/api/{ingestPath}";
            endpoints.MapPost(apiPath, HandleAsync)
                .AllowAnonymous();
        }

        endpoints.MapGet("/api/ingestion/quarantine", ListQuarantineAsync);
        endpoints.MapPost("/api/ingestion/quarantine/{id:guid}/retry", RetryQuarantineAsync);

        return endpoints;
    }

    private static async Task<IResult> HandleAsync(
        HttpRequest request,
        SerilogNdjsonParser parser,
        IngestionQueue queue,
        IOptions<IngestionOptions> options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var ingestOptions = options.Value;
        var logger = loggerFactory.CreateLogger("IngestionEndpoints");

        if (request.ContentLength.HasValue && request.ContentLength.Value > ingestOptions.MaxBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var accepted = 0;
        var rejected = 0;

        await foreach (var batch in parser.ParseBatchesAsync(
                           request.Body,
                           request.ContentType,
                           ingestOptions.MaxBatchSize,
                           cancellationToken))
        {
            accepted += batch.Accepted;
            rejected += batch.Rejected;

            await queue.EnqueueAsync(batch, cancellationToken);
        }

        if (rejected > 0)
        {
            logger.LogWarning("Rejected {RejectedCount} malformed Serilog entries.", rejected);
        }

        return Results.Accepted(value: new { accepted, rejected });
    }

    private static async Task<IResult> ListQuarantineAsync(
        IngestionQuarantineStore store,
        string? status,
        CancellationToken cancellationToken)
    {
        var normalized = (status ?? string.Empty).Trim();
        var resolvedStatus = Enum.TryParse<IngestionQuarantineStatus>(normalized, ignoreCase: true, out var parsed)
            ? parsed
            : IngestionQuarantineStatus.Pending;

        var items = await store.GetByStatusAsync(resolvedStatus, limit: 100, cancellationToken);
        var response = items
            .Select(item => new
            {
                item.Id,
                item.Source,
                item.Error,
                item.Attempts,
                item.CreatedAt
            });

        return Results.Ok(response);
    }

    private static async Task<IResult> RetryQuarantineAsync(
        Guid id,
        IngestionQuarantineStore store,
        CancellationToken cancellationToken)
    {
        await store.IncrementAttemptsAsync(id, DateTimeOffset.UtcNow, cancellationToken);
        return Results.Accepted();
    }
}
