namespace LogStorm.Api.Infrastructure.Storage;

public sealed class IngestionQuarantineEntity
{
    public Guid Id { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
    public IngestionQuarantineStatus Status { get; set; } = IngestionQuarantineStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
}

public enum IngestionQuarantineStatus
{
    Pending,
    Retried,
    Failed
}
