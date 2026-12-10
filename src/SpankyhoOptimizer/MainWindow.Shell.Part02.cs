using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async System.Threading.Tasks.Task ScheduleDeferredSidebarAfterFirstRenderAsync()
    {
        // Each WinUI button and SVG costs native initialization. Building all
        // 21 within ONE UI callback blocked the dispatcher for 35-57 ms.
        // Prepare time-budgeted offscreen batches, then attach the complete
        // menu atomically. Normal-priority small turns avoid the 200ms delay
        // caused by starving low-priority batches behind background UI tasks;
        // no partially built navigation controls become visible.
        await System.Threading.Tasks.Task.Yield();
        if (_windowLifetimeCts.IsCancellationRequested || _mainTabsCompleted) return;

        var root = RootGrid;
        var items = GetAvailableMainSectionItems();
        var prepared = new StackPanel { Spacing = CategoryBar.Spacing };
        var phase = System.Diagnostics.Stopwatch.StartNew();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Yield above has already placed us on a post-first-render UI turn.
        // Preparing the first TextBlock here (12-16ms native cold start)
        // keeps it separate from the button batch without paying for an
        // additional DispatcherQueue turn. The complete menu still attaches
        // atomically only after all buttons have been prepared.
        var labelWarm = System.Diagnostics.Stopwatch.StartNew();
        var firstLabel = CreateMainSidebarLabel(items[0].Title);
        long labelMs = labelWarm.ElapsedMilliseconds;
        if (labelMs >= DeferredSidebarBatchBudgetMs)
            LogService.Info("performance", $"SIDEBAR_FIRST_LABEL_PREPARED ms={labelMs}");
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            () => BuildDeferredSidebarBatch(root, prepared, items, 0, phase, tcs, firstLabel)))
            return;

        _ = await tcs.Task.ConfigureAwait(false);
    }

    private void BuildDeferredSidebarBatch(
        Grid root, StackPanel prepared, (string Title, string Section)[] items, int start,
        System.Diagnostics.Stopwatch phase, TaskCompletionSource<bool> done,
        TextBlock? firstPreparedLabel = null)
    {
        try
        {
            // Theme reconstruction may replace RootGrid before a queued batch runs.
            // Never attach old-theme buttons or mutate the new shell.
            if (_windowLifetimeCts.IsCancellationRequested ||
                !ReferenceEquals(RootGrid, root) || _mainTabsCompleted)
            {
                done.TrySetResult(false);
                return;
            }

            var batch = System.Diagnostics.Stopwatch.StartNew();
            // Native WinUI SVG control creation has a cold-start spike on
            // the first item. Never put more than three controls or more than
            // the 8ms soft budget into the same dispatcher callback.
            int end = start;
            while (end < items.Length && end - start < DeferredSidebarBatchSize)
            {
                var item = items[end];
                AddMainSection(prepared, item.Title, item.Section,
                    end == 0 ? firstPreparedLabel : null);
                end++;
                if (batch.ElapsedMilliseconds >= DeferredSidebarBatchBudgetMs)
                    break;
            }
            long batchMs = batch.ElapsedMilliseconds;
            _deferredSidebarBatchCount++;
            _deferredSidebarLongestBatchMs = Math.Max(_deferredSidebarLongestBatchMs, batchMs);

            if (end < items.Length)
            {
                if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                    () => BuildDeferredSidebarBatch(root, prepared, items, end, phase, done)))
                    done.TrySetResult(false);
                return;
            }

            // Navigation can change while offscreen batches are being built.
            // Correct only stale selected visuals rather than repainting all
            // 21 buttons and triggering native animations unnecessarily.
            foreach (var entry in _categoryButtons)
            {
                bool shouldBeActive = string.Equals(entry.Key, _section, StringComparison.OrdinalIgnoreCase);
                if ((entry.Value.BorderThickness.Left > 0) != shouldBeActive)
                    SetCategoryButtonVisualState(entry.Value, shouldBeActive);
            }

            AttachCompletedMainTabs(prepared, phase, phase.ElapsedMilliseconds);
            done.TrySetResult(true);
        }
        catch (Exception ex)
        {
            done.TrySetException(ex);
        }
    }

    private void CompleteDeferredMainTabs()
    {
        // Theme replacement must still complete synchronously: its caller
        // immediately applies theme resources and restores navigation.
        if (_mainTabsCompleted)
        {
            EnsureSidebarScrollHost();
            return;
        }

        var phase = System.Diagnostics.Stopwatch.StartNew();
        var prepared = new StackPanel { Spacing = CategoryBar.Spacing };
        foreach (var item in GetAvailableMainSectionItems())
            AddMainSection(prepared, item.Title, item.Section);
        AttachCompletedMainTabs(prepared, phase, phase.ElapsedMilliseconds);
    }

    private void AttachCompletedMainTabs(
        StackPanel prepared, System.Diagnostics.Stopwatch phase, long prepareMs)
    {
        CategoryBar = prepared;
        EnsureSidebarScrollHost();
        long attachMs = phase.ElapsedMilliseconds - prepareMs;
        _mainTabsCompleted = true;
        _activeCategory = _section;
    }

    internal async System.Threading.Tasks.Task RunSidebarDeferredSmokeAsync()
    {
        for (int i = 0; i < 40 && !_mainTabsCompleted; i++)
            await System.Threading.Tasks.Task.Delay(25);
        // The startup Overview metadata must never silently diverge from the
        // canonical catalog; assert record value equality after the first
        // frame when the catalog is allowed to initialize during smoke.
        if (StartupOverviewSection != CatalogService.GetSection("overview"))
            throw new InvalidOperationException("Startup Overview metadata drifted from the catalog.");
        if (StartupSystemSection != CatalogService.GetSection("system"))
            throw new InvalidOperationException("Fast System metadata drifted from the catalog.");
        RunSidebarDeferredChecksPhase();
    }

    internal async System.Threading.Tasks.Task RunHeroActionDeferredSmokeAsync()
    {
        for (int i = 0; i < 40 && !_heroActionButtonReady; i++)
            await System.Threading.Tasks.Task.Delay(25);
        if (!_heroActionButtonReady)
            throw new InvalidOperationException("Deferred hero action Button did not replace its startup placeholder.");
        LogService.Info("HERO_ACTION_DEFERRED_SMOKE_OK");
    }


    private static ThemeShadow? _glassNavigationShadow;
    private static Brush? _sidebarActiveBackground;
    private static Brush? _sidebarInactiveBackground;
    private static Brush? _sidebarHoverBackground;
    private static Brush? _sidebarActiveBorder;
    private static Brush? _sidebarInactiveBorder;


}
