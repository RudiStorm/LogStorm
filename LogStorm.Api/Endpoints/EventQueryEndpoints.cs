using System.Text.Json;
using LogStorm.Api.Domain;
using LogStorm.Api.Infrastructure.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LogStorm.Api.Endpoints;

public static class EventQueryEndpoints
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapEventQueryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/events", async (HttpRequest request, IEventStore store, CancellationToken cancellationToken) =>
        {
            var now = DateTimeOffset.UtcNow;

            if (!TryParseDateTimeOffset(request, "from", out var from, out var fromError))
            {
                return (IResult)TypedResults.BadRequest(new { error = fromError });
            }

            if (!TryParseDateTimeOffset(request, "to", out var to, out var toError))
            {
                return (IResult)TypedResults.BadRequest(new { error = toError });
            }

            var toValue = to ?? now;
            var fromValue = from ?? toValue.AddHours(-24);

            if (fromValue > toValue)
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

            var query = new EventQuery
            {
                From = fromValue,
                To = toValue,
                Env = Normalize(request.Query["env"].FirstOrDefault()),
                Service = Normalize(request.Query["service"].FirstOrDefault()),
                Kind = Normalize(request.Query["kind"].FirstOrDefault()),
                Text = Normalize(request.Query["text"].FirstOrDefault()),
                TraceId = Normalize(request.Query["traceId"].FirstOrDefault()),
                Principal = Normalize(request.Query["principal"].FirstOrDefault()),
                Action = Normalize(request.Query["action"].FirstOrDefault()),
                Object = Normalize(request.Query["object"].FirstOrDefault()),
                Page = pageValue,
                PageSize = pageSizeValue
            };

            var result = await store.QueryAsync(query, cancellationToken);
            var response = new PagedResult<EventResponse>
            {
                Items = result.Items.Select(MapResponse).ToList(),
                TotalCount = result.TotalCount,
                Page = result.Page,
                PageSize = result.PageSize
            };

            return (IResult)TypedResults.Ok(response);
        })
        .AllowAnonymous()
        .RequireCors("wasmClient");

        endpoints.MapGet("/api/events/{id:guid}", async (Guid id, IEventStore store, CancellationToken cancellationToken) =>
        {
            var @event = await store.GetByIdAsync(id, cancellationToken);
            return @event is null
                ? (IResult)TypedResults.NotFound()
                : (IResult)TypedResults.Ok(MapResponse(@event));
        })
        .AllowAnonymous()
        .RequireCors("wasmClient");

        return endpoints;
    }

    private static EventResponse MapResponse(Event @event) => new(
        @event.Id,
        @event.Timestamp,
        @event.Kind,
        @event.Env,
        @event.Service,
        @event.Message,
        ResolveLevel(@event.PropsJson, @event.Kind),
        @event.PropsJson,
        @event.TraceId,
        @event.SpanId);

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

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

public sealed record EventResponse(
    Guid Id,
    DateTimeOffset Timestamp,
    string Kind,
    string Env,
    string Service,
    string Message,
    string Level,
    string PropsJson,
    string? TraceId,
    string? SpanId
);
