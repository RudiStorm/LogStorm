using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogAuditExplorer.App.Domain;

namespace LogAuditExplorer.App.Ingestion.CustomDbAudit;

public sealed class CustomDbAuditMapper
{
    public Event Map(JsonElement payload, CustomDbAuditOptions options)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var mapping = options.Mapping ?? new CustomDbAuditMapping();
        var timestampUtc = ResolveTimestampUtc(payload, mapping);

        var database = ResolveString(payload, mapping.ResolveDatabaseField());
        var user = ResolveString(payload, mapping.ResolveUserField());
        var action = ResolveString(payload, mapping.ResolveActionField());
        var table = ResolveString(payload, mapping.ResolveTableField());
        var rowId = ResolveString(payload, mapping.ResolveRowIdField());
        var message = ResolveString(payload, mapping.ResolveMessageField());
        var traceId = ResolveString(payload, mapping.ResolveTraceIdField());
        var spanId = ResolveString(payload, mapping.ResolveSpanIdField());

        var resolvedMessage = string.IsNullOrWhiteSpace(message)
            ? BuildMessage(user, action, table, database)
            : message;

        var props = BuildProps(payload, timestampUtc, database, user, action, table, rowId, traceId, spanId, mapping);
        var rawPayload = payload.GetRawText();
        var dedupeKey = ComputeDedupeKey(timestampUtc, database, user, action, table, rowId, traceId, spanId, rawPayload);

        return new Event
        {
            Kind = "db_audit",
            Env = options.DefaultEnvName,
            Service = options.DefaultServiceName,
            Timestamp = timestampUtc,
            Message = resolvedMessage,
            PropsJson = JsonSerializer.Serialize(props),
            TraceId = string.IsNullOrWhiteSpace(traceId) ? null : traceId,
            SpanId = string.IsNullOrWhiteSpace(spanId) ? null : spanId,
            DedupeKey = dedupeKey
        };
    }

    private static DateTimeOffset ResolveTimestampUtc(JsonElement payload, CustomDbAuditMapping mapping)
    {
        var timestampField = mapping.ResolveTimestampField();
        if (TryGetProperty(payload, timestampField, out var timestampElement))
        {
            var raw = timestampElement.ValueKind == JsonValueKind.String
                ? timestampElement.GetString()
                : timestampElement.ToString();

            if (!string.IsNullOrWhiteSpace(raw)
                && DateTimeOffset.TryParse(
                    raw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
            {
                return parsed.ToUniversalTime();
            }
        }

        return DateTimeOffset.UtcNow;
    }

    private static Dictionary<string, object?> BuildProps(
        JsonElement payload,
        DateTimeOffset timestampUtc,
        string? database,
        string? user,
        string? action,
        string? table,
        string? rowId,
        string? traceId,
        string? spanId,
        CustomDbAuditMapping mapping)
    {
        var props = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["event_time"] = timestampUtc,
            ["database_name"] = database,
            ["server_principal_name"] = user,
            ["action_id"] = action,
            ["object_name"] = table,
            ["table"] = table,
            ["row_id"] = rowId,
            ["user"] = user,
            ["action"] = action,
            ["trace_id"] = traceId,
            ["span_id"] = spanId
        };

        var mappedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            mapping.ResolveTimestampField(),
            mapping.ResolveDatabaseField(),
            mapping.ResolveUserField(),
            mapping.ResolveActionField(),
            mapping.ResolveTableField(),
            mapping.ResolveRowIdField(),
            mapping.ResolveMessageField(),
            mapping.ResolveTraceIdField(),
            mapping.ResolveSpanIdField()
        };

        if (payload.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in payload.EnumerateObject())
            {
                if (mappedFields.Contains(property.Name))
                {
                    continue;
                }

                if (!props.ContainsKey(property.Name))
                {
                    props[property.Name] = property.Value.Clone();
                }
            }
        }

        return props;
    }

    private static string BuildMessage(string? user, string? action, string? table, string? database)
    {
        var userLabel = string.IsNullOrWhiteSpace(user) ? "unknown" : user;
        var actionLabel = string.IsNullOrWhiteSpace(action) ? "action" : action;
        var tableLabel = string.IsNullOrWhiteSpace(table) ? "object" : table;
        var databaseLabel = string.IsNullOrWhiteSpace(database) ? "database" : database;
        return $"{userLabel} {actionLabel} {tableLabel} ({databaseLabel})";
    }

    private static string? ResolveString(JsonElement payload, string fieldName)
    {
        if (!TryGetProperty(payload, fieldName, out var element))
        {
            return null;
        }

        return element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : element.ToString();
    }

    private static bool TryGetProperty(JsonElement payload, string fieldName, out JsonElement value)
    {
        value = default;
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in payload.EnumerateObject())
        {
            if (property.Name.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }

    private static string ComputeDedupeKey(
        DateTimeOffset timestampUtc,
        string? database,
        string? user,
        string? action,
        string? table,
        string? rowId,
        string? traceId,
        string? spanId,
        string rawPayload)
    {
        var parts = new[]
        {
            timestampUtc.ToString("O", CultureInfo.InvariantCulture),
            database ?? string.Empty,
            user ?? string.Empty,
            action ?? string.Empty,
            table ?? string.Empty,
            rowId ?? string.Empty,
            traceId ?? string.Empty,
            spanId ?? string.Empty,
            rawPayload
        };

        var raw = string.Join('\u001F', parts);
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
