namespace LogStorm.Api.Infrastructure.Storage;

public sealed class EventEntity
{
    public Guid Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Kind { get; set; } = "log";
    public string Env { get; set; } = "dev";
    public string Service { get; set; } = "app";
    public string Message { get; set; } = string.Empty;
    public string PropsJson { get; set; } = "{}";
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
    public string DedupeKey { get; set; } = string.Empty;
    public DateTimeOffset IngestedAt { get; set; }
}
