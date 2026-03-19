namespace LogStorm.Api.Infrastructure.Storage;

public sealed class IngestionHealthEntity
{
    public Guid Id { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? LastErrorAt { get; set; }
    public long SuccessCount { get; set; }
    public long ErrorCount { get; set; }
}
