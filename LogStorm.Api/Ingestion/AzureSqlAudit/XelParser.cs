using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.SqlServer.XEvent.XELite;

namespace LogAuditExplorer.App.Ingestion.AzureSqlAudit;

public sealed class XelParser
{
    private static readonly HashSet<string> KnownFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "event_time",
        "action_id",
        "server_principal_name",
        "database_name",
        "object_name",
        "statement",
        "client_ip",
        "application_name",
        "session_id",
        "succeeded"
    };

    public IReadOnlyList<AzureSqlAuditRecord> Parse(string localXelPath)
    {
        if (string.IsNullOrWhiteSpace(localXelPath))
        {
            throw new ArgumentException("XEL path is required.", nameof(localXelPath));
        }

        if (!File.Exists(localXelPath))
        {
            throw new FileNotFoundException("XEL file not found.", localXelPath);
        }

        var records = new List<AzureSqlAuditRecord>();

        var streamer = new XEFileEventStreamer(localXelPath);
        streamer.ReadEventStream(async xEvent =>
        {
            var values = ExtractValues(xEvent);

            var record = new AzureSqlAuditRecord
            {
                Timestamp = GetDateTimeOffset(values, "event_time") ?? xEvent.Timestamp,
                ActionId = GetString(values, "action_id"),
                ServerPrincipal = GetString(values, "server_principal_name"),
                DatabaseName = GetString(values, "database_name"),
                ObjectName = GetString(values, "object_name"),
                Statement = GetString(values, "statement"),
                ClientIp = GetString(values, "client_ip"),
                ApplicationName = GetString(values, "application_name"),
                SessionId = GetLong(values, "session_id"),
                Succeeded = GetBool(values, "succeeded"),
                Extras = BuildExtras(values)
            };

            records.Add(record);
            await Task.CompletedTask;
        }, CancellationToken.None).GetAwaiter().GetResult();

        return records;
    }

    private static Dictionary<string, object?> ExtractValues(IXEvent xEvent)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in xEvent.Fields)
        {
            values[field.Key] = field.Value;
        }

        foreach (var action in xEvent.Actions)
        {
            values[action.Key] = action.Value;
        }

        return values;
    }

    private static Dictionary<string, object?> BuildExtras(Dictionary<string, object?> values)
    {
        var extras = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in values)
        {
            if (!KnownFields.Contains(entry.Key))
            {
                extras[entry.Key] = entry.Value;
            }
        }

        return extras;
    }

    private static string? GetString(Dictionary<string, object?> values, string name)
    {
        if (!values.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static long? GetLong(Dictionary<string, object?> values, string name)
    {
        if (!values.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            long longValue => longValue,
            int intValue => intValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            string stringValue when long.TryParse(stringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static bool? GetBool(Dictionary<string, object?> values, string name)
    {
        if (!values.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            bool boolValue => boolValue,
            byte byteValue => byteValue != 0,
            int intValue => intValue != 0,
            string stringValue when bool.TryParse(stringValue, out var parsed) => parsed,
            string stringValue when int.TryParse(stringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed != 0,
            _ => null
        };
    }

    private static DateTimeOffset? GetDateTimeOffset(Dictionary<string, object?> values, string name)
    {
        if (!values.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            DateTimeOffset dto => dto,
            DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
            string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
            _ => null
        };
    }
}
