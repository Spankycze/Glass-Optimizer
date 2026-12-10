using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private System.Collections.Generic.Dictionary<string, bool> GetDetectedTweakStates()
    {
        // ConcurrentDictionary protects its keys, but cached List<TweakDefinition>
        // and Current/IsLoaded are UI-managed mutable objects.
        if (!DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Overview tweak snapshot must be read on the UI dispatcher.");
        var latest = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in _tweakCache.Values)
        {
            foreach (var tweak in list)
            {
                if (!tweak.IsLoaded || tweak.Id.StartsWith("smoke.", StringComparison.OrdinalIgnoreCase))
                    continue;
                latest[tweak.Id] = tweak.Current;
            }
        }

        return latest;
    }

    private static System.Collections.Generic.Dictionary<string, bool> MergeActiveTweakStates(
        System.Collections.Generic.IReadOnlyDictionary<string, bool> expected,
        System.Collections.Generic.IReadOnlyDictionary<string, bool> detected)
    {
        var merged = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in expected)
            merged[pair.Key] = pair.Value;
        foreach (var pair in detected)
            merged[pair.Key] = pair.Value;
        return merged;
    }

    private static string BuildOverviewActiveTweakStatusText(
        int activeTweaks,
        int knownTweaks,
        string activeSource,
        DateTimeOffset? lastChange)
    {
        if (knownTweaks == 0)
        {
            return lastChange.HasValue
                ? $"Stav tweaků zatím není načten • poslední změna {lastChange.Value.LocalDateTime:dd.MM. HH:mm}"
                : "Stav tweaků zatím není načten";
        }

        return lastChange.HasValue
            ? $"{activeTweaks} aktivních tweaků • změna {lastChange.Value.LocalDateTime:d. M.}"
            : $"{activeTweaks} aktivních tweaků • {activeSource}";
    }

    internal static string RunOverviewActiveTweakMergeSmoke()
    {
        string unknownText = BuildOverviewActiveTweakStatusText(0, 0, "historie", null);
        if (!unknownText.StartsWith("Stav tweaků zatím není načten", StringComparison.Ordinal) ||
            unknownText.StartsWith("0 aktivních", StringComparison.Ordinal))
            throw new InvalidOperationException("Unknown active tweak state is rendered as a false zero.");

        var expected = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["one"] = true,
            ["two"] = true,
            ["three"] = false
        };

        var partialInactive = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["three"] = false
        };
        var mergedPartial = MergeActiveTweakStates(expected, partialInactive);
        if (mergedPartial.Count(x => x.Value) != 2)
            throw new InvalidOperationException("Partial detected tweak state collapsed expected active count.");

        var overrideActive = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["two"] = false
        };
        var mergedOverride = MergeActiveTweakStates(expected, overrideActive);
        if (mergedOverride.Count(x => x.Value) != 1)
            throw new InvalidOperationException("Detected tweak state did not override expected history state.");

        return "OVERVIEW_ACTIVE_TWEAK_MERGE_SMOKE_OK unknown=not-loaded partialActive=2 overrideActive=1";
    }

    private Task BuildOverviewDashboardAsync(CancellationToken token = default)
    {
        int generation = _navigationGeneration;
        token.ThrowIfCancellationRequested();
        var phase = System.Diagnostics.Stopwatch.StartNew();
        double layoutWidth = RootGrid?.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth;
        bool compact = layoutWidth < 1200;
        if (BuildOverviewCachedPath(compact, layoutWidth, phase, generation, token))
            return Task.CompletedTask;
        return BuildOverviewColdPath(compact, phase, token, generation);
    }

    // The six cached gauges must reflow when the actual column breakpoint
    // changes, even if the wider compact/noncompact page-cache key is unchanged.
    // Reposition existing WinUI children: no new charts, samplers or GPU visuals.
    private bool ReflowOverviewGaugeColumns(double windowWidth)
    {
        if (_section != "overview" || _overviewTelemetryGrid is not { Children.Count: 6 } grid ||
            !double.IsFinite(windowWidth) || windowWidth <= 0)
            return false;

        int columns = ReferenceOverviewColumnCount(windowWidth);
        int rows = 6 / columns;
        if (grid.ColumnDefinitions.Count == columns && grid.RowDefinitions.Count == rows)
            return false;

        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (int column = 0; column < columns; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < rows; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int index = 0; index < grid.Children.Count; index++)
        {
            var gauge = (FrameworkElement)grid.Children[index];
            Grid.SetColumn(gauge, index % columns);
            Grid.SetRow(gauge, index / columns);
        }
        // The row count changed, so viewport fitting needs fresh row heights.
        _referenceBaseGaugeRowHeights = null;
        return true;
    }
}
