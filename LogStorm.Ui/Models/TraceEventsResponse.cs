namespace LogAuditExplorer.App.UI.Models;

public sealed class TraceEventsResponse
{
    public string TraceId { get; set; } = string.Empty;
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public List<TraceEventDto> Items { get; set; } = new();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
