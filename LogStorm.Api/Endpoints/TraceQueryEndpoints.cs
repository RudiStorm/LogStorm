using System.Text.Json;
using LogStorm.Api.Domain;
using LogStorm.Api.Infrastructure.Storage;
using LogStorm.Api.Models;
using LogStorm.Api.UI.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LogStorm.Api.Endpoints;

public static class TraceQueryEndpoints
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapTraceQueryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/traces/{traceId}/events", async (string traceId, HttpRequest request, IEventStore store, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(traceId))
            {
                return (IResult)TypedResults.BadRequest(new { error = "TraceId is required." });
            }

            if (!TryParseDateTimeOffset(request, "from", out var from, out var fromError))
            {
                return (IResult)TypedResults.BadRequest(new { error = fromError });
            }

            if (!TryParseDateTimeOffset(request, "to", out var to, out var toError))
            {
                return (IResult)TypedResults.BadRequest(new { error = toError });
            }

            if (from.HasValue && to.HasValue && from > to)
            {
                return (IResult)TypedResults.BadRequest(new { error = "Query parameter 'from' must be less than or equal to 'to'." });
            }

            if (!TryParseInt(request, "page", out var page, out var pageError))
            {
                return (IResult)TypedResults.BadRequest(new { error = pageError });
            }

            if (!TryParseInt(request, "pageSize", out var pageSize, out var pageSizeError))
            {
                return (IResult)TypedResults.BadRequest(new { error = pageSizeError });
            }

            var pageValue = page ?? 1;
            var pageSizeValue = pageSize ?? DefaultPageSize;

            if (pageValue < 1)
            {
                return (IResult)TypedResults.BadRequest(new { error = "Query parameter 'page' must be >= 1." });
            }

            if (pageSizeValue < 1 || pageSizeValue > MaxPageSize)
            {
                return (IResult)TypedResults.BadRequest(new { error = $"Query parameter 'pageSize' must be between 1 and {MaxPageSize}." });
            }

            var query = new TraceQuery
            {
                TraceId = traceId,
                From = from,
                To = to,
                Page = pageValue,
                PageSize = pageSizeValue
            };

            var result = await store.QueryTraceAsync(query, cancellationToken);
            if (result.TotalCount == 0)
            {
                return (IResult)TypedResults.NotFound();
            }

            var response = new TraceEventsResponse
            {
                TraceId = result.TraceId,
                From = result.From,
                To = result.To,
                Items = result.Items.Select(MapResponse).ToList(),
                TotalCount = result.TotalCount,
                Page = result.Page,
                PageSize = result.PageSize
            };

            return (IResult)TypedResults.Ok(response);
        })
        .AllowAnonymous()
        .RequireCors("wasmClient");

        return endpoints;
    }

    private static TraceEventDto MapResponse(Event @event) => new()
    {
        Id = @event.Id,
        Timestamp = @event.Timestamp,
        Kind = @event.Kind,
        Env = @event.Env,
        Service = @event.Service,
        Message = @event.Message,
        Level = ResolveLevel(@event.PropsJson, @event.Kind),
        TraceId = @event.TraceId,
        SpanId = @event.SpanId
    };

    private static string ResolveLevel(string propsJson, string kind)
    {
        var level = TryGetJsonString(propsJson, "level")
            ?? TryGetJsonString(propsJson, "severity");

        if (!string.IsNullOrWhiteSpace(level))
        {
            return level;
        }

        if (string.Equals(kind, "db_audit", StringComparison.OrdinalIgnoreCase))
        {
            return kind;
        }

        return "info";
    }

    private static string? TryGetJsonString(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!document.RootElement.TryGetProperty(propertyName, out var property))
            {
                return null;
            }

            return property.ValueKind switch
            {
                JsonValueKind.String => property.GetString(),
                JsonValueKind.Number => property.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static bool TryParseDateTimeOffset(HttpRequest request, string key, out DateTimeOffset? value, out string? error)
    {
        value = null;
        error = null;

        if (!request.Query.TryGetValue(key, out var values) || string.IsNullOrWhiteSpace(values))
        {
            return true;
        }

        if (DateTimeOffset.TryParse(values.ToString(), out var parsed))
        {
            value = parsed;
            return true;
        }

        error = $"Query parameter '{key}' must be a valid timestamp.";
        return false;
    }

    private static bool TryParseInt(HttpRequest request, string key, out int? value, out string? error)
    {
        value = null;
        error = null;

        if (!request.Query.TryGetValue(key, out var values) || string.IsNullOrWhiteSpace(values))
        {
            return true;
        }

        if (int.TryParse(values.ToString(), out var parsed))
        {
            value = parsed;
            return true;
        }

        error = $"Query parameter '{key}' must be a valid integer.";
        return false;
    }
}
