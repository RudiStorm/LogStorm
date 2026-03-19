namespace LogAuditExplorer.App.UI.Models;

public sealed class EventDetailDto
{
    public Guid Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Env { get; set; } = string.Empty;
    public string Service { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Level { get; set; } = string.Empty;
    public string PropsJson { get; set; } = string.Empty;
    public string? TraceId { get; set; }
    public string? SpanId { get; set; }
}
