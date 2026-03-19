namespace LogAuditExplorer.App.Ingestion.AzureSqlAudit;

public sealed class AzureSqlAuditOptions
{
    public const string DefaultContainer = "sqldbauditlogs";
    public const int DefaultPollSeconds = 60;
    public const int DefaultMinBlobAgeMinutes = 10;
    public const string DefaultRawArchivePath = "/data/archive/audit/raw";
    public const string DefaultCheckpointPath = "/data/archive/audit/checkpoint.json";
    public const string DefaultEnv = "dev";
    public const string DefaultService = "azure-sql";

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
}
