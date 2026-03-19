using System.Globalization;

namespace LogAuditExplorer.App.UI.Models;

public sealed record ExplorerQuery
{
    private const int DefaultPageSize = 50;

    public string QueryText { get; init; } = string.Empty;
    public List<ExplorerFilter> Filters { get; init; } = new();
    public TimeRange Time { get; init; } = new();
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = DefaultPageSize;

    public static ExplorerQuery Default(DateTimeOffset now, string? defaultEnv)
    {
        var filters = new List<ExplorerFilter>();
        if (!string.IsNullOrWhiteSpace(defaultEnv))
        {
            filters.Add(new ExplorerFilter("env", defaultEnv, false, "facet"));
        }

        return new ExplorerQuery
        {
            Filters = filters,
            Time = new TimeRange
            {
                PresetKey = "last-15m",
                RelativeWindow = TimeSpan.FromMinutes(15)
            }.Normalize(),
            Page = 1,
            PageSize = DefaultPageSize
        };
    }

    public ExplorerQuery Normalize()
    {
        var normalizedTime = Time.Normalize();
        var normalizedPage = Page < 1 ? 1 : Page;
        var normalizedPageSize = PageSize < 1 ? DefaultPageSize : PageSize;
        var normalizedFilters = Filters ?? new List<ExplorerFilter>();

        return this with
        {
            Time = normalizedTime,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            Filters = new List<ExplorerFilter>(normalizedFilters)
        };
    }

    public Dictionary<string, object?> ToQueryParameters()
    {
        var normalized = Normalize();
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(normalized.QueryText))
        {
            parameters["q"] = normalized.QueryText;
        }

        if (normalized.Filters.Count > 0)
        {
            parameters["f"] = normalized.Filters
                .Select(filter => $"{filter.Field}:{filter.Value}")
                .ToArray();
        }

        var time = normalized.Time;
        var rangeKey = !string.IsNullOrWhiteSpace(time.PresetKey)
            ? time.PresetKey
            : (time.RelativeWindow.HasValue ? TimeRange.GetPresetKey(time.RelativeWindow.Value) : null);

        if (!string.IsNullOrWhiteSpace(rangeKey))
        {
            parameters["range"] = rangeKey;
        }

        if (time.IsAbsolute && time.RelativeWindow is null && string.IsNullOrWhiteSpace(rangeKey))
        {
            if (time.AbsoluteStart.HasValue)
            {
                parameters["from"] = time.AbsoluteStart.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            }

            if (time.AbsoluteEnd.HasValue)
            {
                parameters["to"] = time.AbsoluteEnd.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            }
        }

        if (time.LiveTail)
        {
            parameters["live"] = "1";
        }

        if (time.AutoRefreshInterval.HasValue && time.AutoRefreshInterval.Value > TimeSpan.Zero)
        {
            parameters["refresh"] = ((int)time.AutoRefreshInterval.Value.TotalSeconds)
                .ToString(CultureInfo.InvariantCulture);
        }

        if (normalized.Page > 1)
        {
            parameters["page"] = normalized.Page.ToString(CultureInfo.InvariantCulture);
        }

        if (normalized.PageSize != DefaultPageSize)
        {
            parameters["pageSize"] = normalized.PageSize.ToString(CultureInfo.InvariantCulture);
        }

        return parameters;
    }

    public static ExplorerQuery ApplyQueryParameters(
        IReadOnlyDictionary<string, string?> query,
        DateTimeOffset now,
        string defaultEnv)
    {
        var result = Default(now, defaultEnv);

        if (query.TryGetValue("q", out var queryText) && !string.IsNullOrWhiteSpace(queryText))
        {
            result = result with { QueryText = queryText };
        }

        if (TryParseInt(query, "page", out var page))
        {
            result = result with { Page = page };
        }

        if (TryParseInt(query, "pageSize", out var pageSize))
        {
            result = result with { PageSize = pageSize };
        }

        var filterValues = GetFilterValues(query);
        if (filterValues.Count > 0)
        {
            var filters = new List<ExplorerFilter>();
            foreach (var token in filterValues)
            {
                var parsedFilter = ParseFilterToken(token);
                if (parsedFilter is not null)
                {
                    filters.Add(parsedFilter);
                }
            }

            if (filters.Count > 0)
            {
                result = result with { Filters = filters };
            }
        }

        var liveTail = TryParseBool(query, "live");
        var refresh = TryParseRefresh(query, "refresh");

        var time = result.Time;
        var hasFrom = TryParseDate(query, "from", out var from);
        var hasTo = TryParseDate(query, "to", out var to);
        if (hasFrom || hasTo)
        {
            time = new TimeRange
            {
                AbsoluteStart = from,
                AbsoluteEnd = to,
                LiveTail = liveTail,
                AutoRefreshInterval = refresh
            };
        }
        else if (query.TryGetValue("range", out var range) && !string.IsNullOrWhiteSpace(range))
        {
            time = new TimeRange
            {
                PresetKey = range,
                RelativeWindow = TimeRange.TryGetPresetWindow(range),
                LiveTail = liveTail,
                AutoRefreshInterval = refresh
            };
        }
        else if (liveTail || refresh.HasValue)
        {
            time = time with
            {
                LiveTail = liveTail,
                AutoRefreshInterval = refresh
            };
        }

        result = result with { Time = time.Normalize() };

        return result.Normalize();
    }

    private static bool TryParseInt(IReadOnlyDictionary<string, string?> query, string key, out int value)
    {
        value = 0;
        if (!query.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseDate(IReadOnlyDictionary<string, string?> query, string key, out DateTimeOffset? value)
    {
        value = null;
        if (!query.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static TimeSpan? TryParseRefresh(IReadOnlyDictionary<string, string?> query, string key)
    {
        if (!query.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return null;
    }

    private static bool TryParseBool(IReadOnlyDictionary<string, string?> query, string key)
    {
        if (!query.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return raw.Equals("1", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("true", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> GetFilterValues(IReadOnlyDictionary<string, string?> query)
    {
        if (query.TryGetValue("f", out var raw) && !string.IsNullOrWhiteSpace(raw))
        {
            return SplitFilterValues(raw);
        }

        if (query.TryGetValue("filters", out var filtersRaw) && !string.IsNullOrWhiteSpace(filtersRaw))
        {
            return SplitFilterValues(filtersRaw);
        }

        return new List<string>();
    }

    private static List<string> SplitFilterValues(string raw)
    {
        var separator = raw.Contains('|', StringComparison.Ordinal) ? '|' : ',';
        return raw.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private static ExplorerFilter? ParseFilterToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var separatorIndex = token.IndexOf(':');
        if (separatorIndex <= 0 || separatorIndex == token.Length - 1)
        {
            return null;
        }

        var field = token[..separatorIndex];
        var value = token[(separatorIndex + 1)..];
        if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var isQuoted = value.Contains(' ', StringComparison.Ordinal);
        return new ExplorerFilter(field, value, isQuoted, "query");
    }
}
