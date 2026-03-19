namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditOptions
{
    public const string DefaultContainer = "customdbauditlogs";
    public const int DefaultPollSeconds = 60;
    public const int DefaultMinBlobAgeMinutes = 10;
    public const string DefaultRawArchivePath = "/data/archive/custom-db-audit/raw";
    public const string DefaultCheckpointPath = "/data/archive/custom-db-audit/checkpoint.json";
    public const string DefaultEnv = "dev";
    public const string DefaultService = "custom-db";

    public bool Enabled { get; set; }
    public string ConnectionString { get; set; } = string.Empty;
    public string Container { get; set; } = DefaultContainer;
    public int PollSeconds { get; set; } = DefaultPollSeconds;
    public int MinBlobAgeMinutes { get; set; } = DefaultMinBlobAgeMinutes;
    public bool DeleteAfterIngest { get; set; }
    public string RawArchivePath { get; set; } = DefaultRawArchivePath;
    public string CheckpointPath { get; set; } = DefaultCheckpointPath;
    public string DefaultEnvName { get; set; } = DefaultEnv;
    public string DefaultServiceName { get; set; } = DefaultService;
    public CustomDbAuditMapping Mapping { get; set; } = new();
}
