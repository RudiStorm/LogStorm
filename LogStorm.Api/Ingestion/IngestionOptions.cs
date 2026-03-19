namespace LogStorm.Api.Ingestion;

public sealed class IngestionOptions
{
    public const int DefaultMaxBytes = 1_048_576;
    public const int DefaultQueueCapacity = 1_000;
    public const int DefaultMaxBatchSize = 500;
    public const int DefaultQuarantineRetryIntervalSeconds = 30;
    public const int DefaultQuarantineRetryBatchSize = 100;
    public const string DefaultIngestPath = "/ingest/logs";
    public const string DefaultEnv = "dev";
    public const string DefaultService = "app";

    public string DefaultEnvName { get; set; } = DefaultEnv;
    public string DefaultServiceName { get; set; } = DefaultService;
    public int MaxBytes { get; set; } = DefaultMaxBytes;
    public int MaxBatchSize { get; set; } = DefaultMaxBatchSize;
    public int QueueCapacity { get; set; } = DefaultQueueCapacity;
    public int QuarantineRetryIntervalSeconds { get; set; } = DefaultQuarantineRetryIntervalSeconds;
    public int QuarantineRetryBatchSize { get; set; } = DefaultQuarantineRetryBatchSize;
    public string IngestPath { get; set; } = DefaultIngestPath;
}

