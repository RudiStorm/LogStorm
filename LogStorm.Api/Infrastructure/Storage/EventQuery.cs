namespace LogStorm.Api.Infrastructure.Storage;

public sealed class EventQuery
{
    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }
    public string? Env { get; init; }
    public string? Service { get; init; }
    public string? Kind { get; init; }
    public string? Text { get; init; }
    public string? TraceId { get; init; }
    public string? Principal { get; init; }
    public string? Action { get; init; }
    public string? Object { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 100;
}
