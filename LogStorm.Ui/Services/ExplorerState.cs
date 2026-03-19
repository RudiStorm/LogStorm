using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using LogAuditExplorer.App.UI.Models;

namespace LogAuditExplorer.App.UI.Services;

public sealed class ExplorerState : IDisposable
{
    private readonly NavigationManager _navigationManager;
    private readonly string _defaultEnv;
    private Timer? _refreshTimer;
    private bool _suppressNextLocationChange;

    public ExplorerState(NavigationManager navigationManager, IOptions<ExplorerUiOptions> options)
    {
        _navigationManager = navigationManager;
        _defaultEnv = options.Value.DefaultEnvName ?? string.Empty;
        Current = ExplorerQuery.Default(DateTimeOffset.UtcNow, _defaultEnv);

        _navigationManager.LocationChanged += OnLocationChanged;
    }

    public ExplorerQuery Current { get; private set; }

    public event EventHandler? StateChanged;

    public event EventHandler? RefreshRequested;

    public void InitializeFromUri(string uri)
    {
        var parsed = QueryHelpers.ParseQuery(new Uri(uri).Query);
        var flattened = FlattenQuery(parsed);
        var next = ExplorerQuery.ApplyQueryParameters(flattened, DateTimeOffset.UtcNow, _defaultEnv);

        if (!HasEquivalentParameters(Current, next))
        {
            Current = next;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateFromUi(ExplorerQuery next, bool pushHistory)
    {
        var normalized = next.Normalize();
        if (HasEquivalentParameters(Current, normalized))
        {
            Current = normalized;
            return;
        }

        var targetUri = _navigationManager.GetUriWithQueryParameters(normalized.ToQueryParameters());
        if (!string.Equals(targetUri, _navigationManager.Uri, StringComparison.Ordinal))
        {
            _suppressNextLocationChange = true;
            _navigationManager.NavigateTo(targetUri, replace: !pushHistory);
        }

        Current = normalized;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetAutoRefresh(TimeSpan? interval)
    {
        if (!interval.HasValue || interval.Value <= TimeSpan.Zero)
        {
            _refreshTimer?.Dispose();
            _refreshTimer = null;
            return;
        }

        if (_refreshTimer is null)
        {
            _refreshTimer = new Timer(OnRefreshTimer, null, interval.Value, interval.Value);
        }
        else
        {
            _refreshTimer.Change(interval.Value, interval.Value);
        }
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs args)
    {
        if (_suppressNextLocationChange)
        {
            _suppressNextLocationChange = false;
            return;
        }

        InitializeFromUri(args.Location);
    }

    private void OnRefreshTimer(object? state)
    {
        var now = DateTimeOffset.UtcNow;
        if (Current.Time.LiveTail)
        {
            var updatedTime = Current.Time.WithLiveTailNow(now).Normalize();
            Current = Current with { Time = updatedTime };
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private static Dictionary<string, string?> FlattenQuery(
        IReadOnlyDictionary<string, Microsoft.Extensions.Primitives.StringValues> query)
    {
        var flattened = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in query)
        {
            if (entry.Key.Equals("f", StringComparison.OrdinalIgnoreCase))
            {
                var combined = string.Join('|', entry.Value.Where(value => !string.IsNullOrWhiteSpace(value)));
                if (!string.IsNullOrWhiteSpace(combined))
                {
                    flattened[entry.Key] = combined;
                }

                continue;
            }

            flattened[entry.Key] = entry.Value.ToString();
        }

        return flattened;
    }

    private static bool HasEquivalentParameters(ExplorerQuery left, ExplorerQuery right)
    {
        var leftParameters = left.Normalize().ToQueryParameters();
        var rightParameters = right.Normalize().ToQueryParameters();

        if (leftParameters.Count != rightParameters.Count)
        {
            return false;
        }

        foreach (var entry in leftParameters)
        {
            if (!rightParameters.TryGetValue(entry.Key, out var rightValue))
            {
                return false;
            }

            if (!AreParameterValuesEquivalent(entry.Value, rightValue))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreParameterValuesEquivalent(object? left, object? right)
    {
        if (left is null && right is null)
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (left is IEnumerable<string> leftList && right is IEnumerable<string> rightList)
        {
            return leftList.SequenceEqual(rightList);
        }

        return string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _navigationManager.LocationChanged -= OnLocationChanged;
        _refreshTimer?.Dispose();
    }
}
