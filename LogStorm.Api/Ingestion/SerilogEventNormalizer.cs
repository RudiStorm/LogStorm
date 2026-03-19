using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LogStorm.Api.Domain;
using Microsoft.Extensions.Options;

namespace LogStorm.Api.Ingestion;

public sealed class SerilogEventNormalizer
{
    private const string DedupeSource = "serilog_http";
    private readonly IngestionOptions _options;

    public SerilogEventNormalizer(IOptions<IngestionOptions> options)
    {
        _options = options.Value;
    }

    public bool TryNormalize(JsonDocument document, out Event? @event)
    {
        var root = document.RootElement;
        if (!TryGetTimestamp(root, out var timestamp))
        {
            @event = null;
            return false;
        }

        timestamp = timestamp.ToUniversalTime();

        var message = GetMessage(root);
        var level = GetCanonicalLevel(root);
        var propsJson = GetPropsJson(root, level);
        var traceId = GetTraceId(root);
        var spanId = GetSpanId(root);
        var env = GetEnv(root) ?? _options.DefaultEnvName;
        var service = GetService(root) ?? _options.DefaultServiceName;
        var messageTemplate = GetMessageTemplate(root);
        var dedupeKey = ComputeDedupeKey(timestamp, level, messageTemplate, message, propsJson, traceId, spanId, env, service);

        @event = new Event
        {
            Timestamp = timestamp,
            Message = message,
            PropsJson = propsJson,
            TraceId = traceId,
            SpanId = spanId,
            Env = env,
            Service = service,
            DedupeKey = dedupeKey
        };

        return true;
    }

    private static bool TryGetTimestamp(JsonElement root, out DateTimeOffset timestamp)
    {
        if (TryGetDateTimeOffset(root, "Timestamp", out timestamp))
        {
            return true;
        }

        if (TryGetDateTimeOffset(root, "@t", out timestamp))
        {
            return true;
        }

        timestamp = default;
        return false;
    }

    private static string GetMessage(JsonElement root)
    {
        return GetString(root, "RenderedMessage")
            ?? GetString(root, "Message")
            ?? GetString(root, "@m")
            ?? GetString(root, "@mt")
            ?? string.Empty;
    }

    private static string GetMessageTemplate(JsonElement root)
    {
        return GetString(root, "MessageTemplate")
            ?? GetString(root, "@mt")
            ?? string.Empty;
    }

    private static string GetPropsJson(JsonElement root, string? canonicalLevel)
    {
        var props = new JsonObject();

        foreach (var property in root.EnumerateObject())
        {
            if (IsExcludedTopLevelProperty(property.Name))
            {
                continue;
            }

            props[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }

        if (TryGetPropertiesObject(root, out var properties))
        {
            foreach (var property in properties.EnumerateObject())
            {
                props[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            }
        }

        if (!string.IsNullOrWhiteSpace(canonicalLevel))
        {
            props["level"] = canonicalLevel;
        }

        return props.Count == 0 ? "{}" : props.ToJsonString();
    }

    private static string ComputeDedupeKey(
        DateTimeOffset timestamp,
        string? canonicalLevel,
        string messageTemplate,
        string message,
        string propsJson,
        string? traceId,
        string? spanId,
        string env,
        string service)
    {
        var levelValue = canonicalLevel ?? string.Empty;
        var traceValue = traceId ?? string.Empty;
        var spanValue = spanId ?? string.Empty;
        var timestampValue = timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        var payload = string.Join("\n",
            DedupeSource,
            timestampValue,
            levelValue,
            messageTemplate,
            message,
            propsJson,
            traceValue,
            spanValue,
            env,
            service);

        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static readonly HashSet<string> ExcludedTopLevelProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "@t",
        "@mt",
        "@m",
        "@l",
        "@x",
        "@i",
        "@tr",
        "@sp",
        "@p",
        "Timestamp",
        "Level",
        "MessageTemplate",
        "RenderedMessage",
        "TraceId",
        "SpanId",
        "Env",
        "Environment",
        "Service",
        "Properties"
    };

    private static bool IsExcludedTopLevelProperty(string name)
    {
        return ExcludedTopLevelProperties.Contains(name);
    }

    private static bool TryGetPropertiesObject(JsonElement root, out JsonElement properties)
    {
        if (root.TryGetProperty("Properties", out properties)
            && properties.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        if (root.TryGetProperty("@p", out properties)
            && properties.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        properties = default;
        return false;
    }

    private static string? GetCanonicalLevel(JsonElement root)
    {
        var level = GetString(root, "Level")
            ?? GetString(root, "@l");

        if (string.IsNullOrWhiteSpace(level))
        {
            return null;
        }

        var normalized = level.Trim();
        return normalized.ToLowerInvariant() switch
        {
            "verbose" => "trace",
            "debug" => "debug",
            "information" => "info",
            "warning" => "warn",
            "error" => "error",
            "fatal" => "fatal",
            _ => normalized.ToLowerInvariant()
        };
    }

    private static string? GetTraceId(JsonElement root)
    {
        return GetString(root, "TraceId")
            ?? GetString(root, "traceId")
            ?? GetString(root, "@tr");
    }

    private static string? GetSpanId(JsonElement root)
    {
        return GetString(root, "SpanId")
            ?? GetString(root, "spanId")
            ?? GetString(root, "@sp");
    }

    private static string? GetEnv(JsonElement root)
    {
        return GetString(root, "Env")
            ?? GetString(root, "Environment")
            ?? GetStringFromProperties(root, "Env")
            ?? GetStringFromProperties(root, "Environment");
    }

    private static string? GetService(JsonElement root)
    {
        return GetString(root, "Service")
            ?? GetString(root, "service")
            ?? GetStringFromProperties(root, "Service")
            ?? GetStringFromProperties(root, "service");
    }

    private static string? GetStringFromProperties(JsonElement root, string name)
    {
        if (root.TryGetProperty("Properties", out var properties)
            && properties.ValueKind == JsonValueKind.Object
            && TryGetString(properties, name, out var value))
        {
            return value;
        }

        if (root.TryGetProperty("@p", out var compactProperties)
            && compactProperties.ValueKind == JsonValueKind.Object
            && TryGetString(compactProperties, name, out var compactValue))
        {
            return compactValue;
        }

        return null;
    }

    private static string? GetString(JsonElement element, string name)
    {
        return TryGetString(element, name, out var value) ? value : null;
    }

    private static bool TryGetString(JsonElement element, string name, out string? value)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString();
            return !string.IsNullOrWhiteSpace(value);
        }

        value = null;
        return false;
    }

    private static bool TryGetDateTimeOffset(JsonElement element, string name, out DateTimeOffset timestamp)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(property.GetString(), out timestamp))
        {
            return true;
        }

        timestamp = default;
        return false;
    }
}
