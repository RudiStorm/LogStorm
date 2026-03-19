using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogAuditExplorer.App.Domain;

namespace LogAuditExplorer.App.Ingestion.AzureSqlAudit;

public sealed class AuditMapper
{
    public Event Map(AzureSqlAuditRecord record, AzureSqlAuditOptions options)
    {
        if (record is null)
        {
            throw new ArgumentNullException(nameof(record));
        }

        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var timestampUtc = record.Timestamp.ToUniversalTime();
        var statement = record.Statement ?? string.Empty;
        var statementTruncated = statement.Length >= 4000;

        var props = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["event_time"] = timestampUtc,
            ["action_id"] = record.ActionId,
            ["server_principal_name"] = record.ServerPrincipal,
            ["database_name"] = record.DatabaseName,
            ["object_name"] = record.ObjectName,
            ["statement"] = record.Statement,
            ["client_ip"] = record.ClientIp,
            ["application_name"] = record.ApplicationName,
            ["session_id"] = record.SessionId,
            ["succeeded"] = record.Succeeded,
            ["statement_truncated"] = statementTruncated
        };

        foreach (var entry in record.Extras)
        {
            if (!props.ContainsKey(entry.Key))
            {
                props[entry.Key] = entry.Value;
            }
        }

        var principal = record.ServerPrincipal ?? "unknown";
        var action = record.ActionId ?? "action";
        var objectName = record.ObjectName ?? "object";
        var database = record.DatabaseName ?? "database";
        var message = $"{principal} {action} {objectName} ({database})";

        var dedupeKey = ComputeDedupeKey(timestampUtc, record);

        return new Event
        {
            Kind = "db_audit",
            Env = options.DefaultEnvName,
            Service = options.DefaultServiceName,
            Timestamp = timestampUtc,
            Message = message,
            PropsJson = JsonSerializer.Serialize(props),
            DedupeKey = dedupeKey
        };
    }

    private static string ComputeDedupeKey(DateTimeOffset timestampUtc, AzureSqlAuditRecord record)
    {
        var parts = new[]
        {
            timestampUtc.ToString("O", CultureInfo.InvariantCulture),
            record.ActionId ?? string.Empty,
            record.ServerPrincipal ?? string.Empty,
            record.DatabaseName ?? string.Empty,
            record.ObjectName ?? string.Empty,
            record.Statement ?? string.Empty,
            record.SessionId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            record.ClientIp ?? string.Empty,
            record.ApplicationName ?? string.Empty,
            record.Succeeded?.ToString() ?? string.Empty
        };

        var raw = string.Join('\u001F', parts);
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
