namespace LogAuditExplorer.App.Archive;

public sealed class ArchiveOptions
{
    public const string DefaultPath = "archive";
    public const string DefaultFormat = "ndjson";
    public const int DefaultRotationMinutes = 60;

    public string Path { get; set; } = DefaultPath;
    public string Format { get; set; } = DefaultFormat;
    public int RotationMinutes { get; set; } = DefaultRotationMinutes;
}
