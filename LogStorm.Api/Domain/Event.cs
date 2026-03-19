namespace LogStorm.Api.Domain;

public sealed class Event
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset Timestamp { get; init; }
    public string Kind { get; init; } = "log";
    public string Env { get; init; } = "dev";
    public string Service { get; init; } = "app";
    public string Message { get; init; } = string.Empty;
    public string PropsJson { get; init; } = "{}";
    public string? TraceId { get; init; }
    public string? SpanId { get; init; }
    public string DedupeKey { get; init; } = string.Empty;
}
