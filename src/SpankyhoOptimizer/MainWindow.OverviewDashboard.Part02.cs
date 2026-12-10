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

        if (_overviewPageCache != null && _overviewTextRefs != null && _overviewCacheCompact == compact)
        {
            Span<long> perElementMs = stackalloc long[3];
            int attachedIndex = 0;
            foreach (var element in _overviewPageCache)
            {
                long elementBeforeMs = phase.ElapsedMilliseconds;
                AttachCachedElement(element, deferHostInvalidation: true);
                if (attachedIndex < perElementMs.Length)
                    perElementMs[attachedIndex] = phase.ElapsedMilliseconds - elementBeforeMs;
                attachedIndex++;
            }
            // Reused cached children each invalidate their own layout slot, while
            // the common hosts are invalidated only once after the complete reattach.
            ContentStack.InvalidateMeasure();
            ContentStack.InvalidateArrange();
            _contentLayerHost?.InvalidateMeasure();
            PageHost?.InvalidateMeasure();
            long elementsMs = phase.ElapsedMilliseconds;
            // Compact (<1200px) spans BOTH the two-column and three-column
            // gauge breakpoints. Cached visuals must follow the live width
            // without allocating six replacement gauges or a new chart.
            ReflowOverviewGaugeColumns(layoutWidth);
            _overviewPageCacheUsedAt = DateTime.UtcNow;
            if (_overviewGaugeHost is { } cachedGaugeHost &&
                _overviewTelemetryGrid is not { Children.Count: 6 })
                ScheduleOverviewGaugeCards(cachedGaugeHost, token);
            var refs = _overviewTextRefs;
            if (_overviewMetricsHost is { Children.Count: 0 } metricsHost &&
                _overviewLiveHost is { } liveHost && liveHost.Children.Count == 0)
                ScheduleOverviewCards(metricsHost, liveHost, refs, compact, token);
            long cardsMs = phase.ElapsedMilliseconds - elementsMs;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "overview") return;
                var cachedSnapshotTask = HardwareSnapshotService.GetOverviewAsync(false, token);
                SafeTaskService.Forget(
                    CompleteOverviewDashboardAsync(cachedSnapshotTask, refs.Cpu, refs.Gpu, refs.Ram, refs.Disk, refs.Os, refs.Board, refs.Power, refs.Network, refs.Driver, refs.History, refs.Windows, token, generation),
                    "overview", "Overview cached data refresh");
            });
            long attachMs = phase.ElapsedMilliseconds;
            if (attachMs >= 15)
                LogService.Info("performance",
                    $"OVERVIEW_CACHE_PHASE totalMs={attachMs} elementsMs={elementsMs} cardsMs={cardsMs} " +
                    $"dispatcherMs={attachMs - elementsMs - cardsMs} element0Ms={perElementMs[0]} element1Ms={perElementMs[1]} element2Ms={perElementMs[2]} count={attachedIndex}");
            if (attachMs >= 5)
                LogService.Info("performance", $"OVERVIEW_CACHE_HIT attachMs={attachMs} compact={compact}");
            return Task.CompletedTask;
        }

        if (_overviewPageCache != null || _overviewTextRefs != null)
            InvalidateOverviewPageCache(forceRelease: true);
        else
            ReleaseOverviewGaugeVisuals();

        var snapshotTask = HardwareSnapshotService.GetOverviewAsync(false, token);
        long snapshotKickoffMs = phase.ElapsedMilliseconds;

        var gauges = new Grid
        {
            Margin = new Thickness(0, 0, 0, 2)
        };
        _overviewGaugeHost = gauges;
        ContentStack.Children.Add(gauges);
        long gaugesMs = phase.ElapsedMilliseconds;

        var metrics = new Grid
        {
            Margin = new Thickness(0),
            MinHeight = 0,
            Visibility = Visibility.Collapsed
        };
        _overviewMetricsHost = metrics;

        var cpuValue = new TextBlock { Text = "Načítám…", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var gpuValue = new TextBlock { Text = "Načítám…", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var ramValue = new TextBlock { Text = "Načítám…", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var diskValue = new TextBlock { Text = "Načítám…", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var osValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var boardValue = new TextBlock { Text = "Načítám…", FontSize = 10.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap };
        long primaryRefsMs = phase.ElapsedMilliseconds;

        ContentStack.Children.Add(metrics);
        long metricsMs = phase.ElapsedMilliseconds - gaugesMs;

        var live = new Grid
        {
            MinHeight = 0,
            Margin = new Thickness(0, 0, 0, 2)
        };
        _overviewLiveHost = live;

        var powerValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var networkValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var driverValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var historyValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        var windowsValue = new TextBlock { Text = "Načítám…", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };
        long secondaryRefsMs = phase.ElapsedMilliseconds;

        ContentStack.Children.Add(live);
        long liveMs = phase.ElapsedMilliseconds - gaugesMs - metricsMs;

        _overviewTextRefs = new OverviewTextRefs
        {
            Cpu = cpuValue,
            Gpu = gpuValue,
            Ram = ramValue,
            Disk = diskValue,
            Os = osValue,
            Board = boardValue,
            Power = powerValue,
            Network = networkValue,
            Driver = driverValue,
            History = historyValue,
            Windows = windowsValue
        };
        _overviewPageCache = SnapshotChildren(ContentStack);
        _overviewCacheCompact = compact;
        _overviewPageCacheUsedAt = DateTime.UtcNow;

        long cacheMs = phase.ElapsedMilliseconds;
        ScheduleOverviewGaugeCards(gauges, token);
        ScheduleOverviewCards(metrics, live, _overviewTextRefs, compact, token);
        long scheduleMs = phase.ElapsedMilliseconds;

        SafeTaskService.Forget(CompleteOverviewDashboardAsync(snapshotTask, cpuValue, gpuValue, ramValue, diskValue, osValue, boardValue, powerValue, networkValue, driverValue, historyValue, windowsValue, token, generation),
            "overview", "Overview data");
        long forgetMs = phase.ElapsedMilliseconds;
        long overviewUiMs = forgetMs;
        // Avoid synchronous perf logging on the normal Overview cold path.
        // Only unusually slow builds are worth emitting to disk.
        if (overviewUiMs >= 10)
            LogService.Info("performance",
                $"OVERVIEW_UI_PHASE snapshotKickoffMs={snapshotKickoffMs} gaugesMs={gaugesMs - snapshotKickoffMs} primaryRefsMs={primaryRefsMs - gaugesMs} metricsAttachMs={gaugesMs + metricsMs - primaryRefsMs} liveShellMs={gaugesMs + metricsMs + liveMs - (gaugesMs + metricsMs)} secondaryRefsMs={secondaryRefsMs - (gaugesMs + metricsMs)} cacheMs={cacheMs - secondaryRefsMs} scheduleMs={scheduleMs - cacheMs} forgetMs={forgetMs - scheduleMs} totalMs={overviewUiMs} compact={compact}");

        return Task.CompletedTask;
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
