namespace LogAuditExplorer.App.UI.Models;

public sealed record TimeRange
{
    private static readonly IReadOnlyDictionary<string, TimeSpan> PresetWindows =
        new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase)
        {
            ["last-15m"] = TimeSpan.FromMinutes(15),
            ["last-1h"] = TimeSpan.FromHours(1),
            ["last-6h"] = TimeSpan.FromHours(6),
            ["last-24h"] = TimeSpan.FromHours(24),
            ["last-7d"] = TimeSpan.FromDays(7)
        };

    public DateTimeOffset? AbsoluteStart { get; init; }
    public DateTimeOffset? AbsoluteEnd { get; init; }
    public string? PresetKey { get; init; }
    public TimeSpan? RelativeWindow { get; init; }
    public bool LiveTail { get; init; }
    public TimeSpan? AutoRefreshInterval { get; init; }

    public bool IsAbsolute => AbsoluteStart.HasValue || AbsoluteEnd.HasValue;

    public DateTimeOffset? EffectiveStart(DateTimeOffset now)
    {
        if (IsAbsolute)
        {
            return AbsoluteStart ?? AbsoluteEnd;
        }

        if (RelativeWindow.HasValue)
        {
            return now - RelativeWindow.Value;
        }

        return null;
    }

    public DateTimeOffset? EffectiveEnd(DateTimeOffset now)
    {
        if (IsAbsolute)
        {
            return AbsoluteEnd ?? AbsoluteStart;
        }

        if (RelativeWindow.HasValue)
        {
            return now;
        }

        return null;
    }

    public TimeRange Normalize()
    {
        var absoluteStart = AbsoluteStart;
        var absoluteEnd = AbsoluteEnd;
        var relativeWindow = RelativeWindow;
        var presetKey = PresetKey;

        if (!string.IsNullOrWhiteSpace(presetKey) && !relativeWindow.HasValue)
        {
            relativeWindow = TryGetPresetWindow(presetKey);
        }

        if (relativeWindow.HasValue && string.IsNullOrWhiteSpace(presetKey))
        {
            presetKey = GetPresetKey(relativeWindow.Value);
        }

        if (IsAbsolute && !LiveTail)
        {
            relativeWindow = null;
            presetKey = null;
        }
        else if (!LiveTail)
        {
            absoluteStart = null;
            absoluteEnd = null;
        }

        if (absoluteStart.HasValue && absoluteEnd.HasValue && absoluteEnd < absoluteStart)
        {
            absoluteEnd = absoluteStart;
        }

        return this with
        {
            AbsoluteStart = absoluteStart,
            AbsoluteEnd = absoluteEnd,
            RelativeWindow = relativeWindow,
            PresetKey = presetKey
        };
    }

    public TimeRange WithLiveTailNow(DateTimeOffset now)
    {
        if (!RelativeWindow.HasValue)
        {
            return this;
        }

        return this with
        {
            AbsoluteStart = now - RelativeWindow.Value,
            AbsoluteEnd = now
        };
    }

    public static TimeSpan? TryGetPresetWindow(string? presetKey)
    {
        if (string.IsNullOrWhiteSpace(presetKey))
        {
            return null;
        }

        return PresetWindows.TryGetValue(presetKey, out var window) ? window : null;
    }

    public static string? GetPresetKey(TimeSpan window)
    {
        foreach (var entry in PresetWindows)
        {
            if (entry.Value == window)
            {
                return entry.Key;
            }
        }

        return null;
    }
}
