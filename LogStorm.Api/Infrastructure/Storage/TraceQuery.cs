namespace LogStorm.Api.Infrastructure.Storage;

public sealed class TraceQuery
{
    public string TraceId { get; init; } = string.Empty;
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 100;
}
