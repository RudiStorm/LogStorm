using System;
using System.Collections.Generic;

namespace LogAuditExplorer.App.Ingestion.AzureSqlAudit;

public sealed class AzureSqlAuditRecord
{
    public DateTimeOffset Timestamp { get; init; }
    public string? ActionId { get; init; }
    public string? ServerPrincipal { get; init; }
    public string? DatabaseName { get; init; }
    public string? ObjectName { get; init; }
    public string? Statement { get; init; }
    public string? ClientIp { get; init; }
    public string? ApplicationName { get; init; }
    public long? SessionId { get; init; }
    public bool? Succeeded { get; init; }
    public Dictionary<string, object?> Extras { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
