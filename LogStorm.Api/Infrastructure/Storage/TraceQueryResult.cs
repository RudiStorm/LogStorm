using LogStorm.Api.Domain;

namespace LogStorm.Api.Infrastructure.Storage;

public sealed class TraceQueryResult
{
    public IReadOnlyList<Event> Items { get; init; } = Array.Empty<Event>();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public string TraceId { get; init; } = string.Empty;
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
}
