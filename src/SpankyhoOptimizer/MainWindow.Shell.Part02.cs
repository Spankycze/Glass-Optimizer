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
        var items = GetAvailableMainSectionItems();
        int expectedSidebarItems = items.Length;
        // A cold asset decode may end a batch early, so the number of turns
        // is intentionally adaptive while each turn remains small.
        if (_deferredSidebarBatchCount != 0 &&
            (_deferredSidebarBatchCount < (expectedSidebarItems + DeferredSidebarBatchSize - 1) / DeferredSidebarBatchSize ||
             _deferredSidebarBatchCount > expectedSidebarItems ||
             _deferredSidebarLongestBatchMs <= 0))
            throw new InvalidOperationException(
                $"Deferred sidebar budgeted batching failed: batches={_deferredSidebarBatchCount} maxMs={_deferredSidebarLongestBatchMs}.");
        if (!_mainTabsCompleted || CategoryBar.Children.Count != expectedSidebarItems || _categoryButtons.Count != expectedSidebarItems)
            throw new InvalidOperationException($"Deferred sidebar incomplete: completed={_mainTabsCompleted} children={CategoryBar.Children.Count} buttons={_categoryButtons.Count} expected={expectedSidebarItems}.");

        if (_mainTabsShell?.Child is not ScrollViewer { VerticalScrollMode: ScrollMode.Enabled, VerticalScrollBarVisibility: ScrollBarVisibility.Hidden } scrollHost ||
            !ReferenceEquals(scrollHost.Content, CategoryBar))
            throw new InvalidOperationException("Sidebar scrolling host/atomic attachment invariant broken.");

        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Button button in _categoryButtons.Values)
        {
            if (button.Tag is not string section || button.Content is not StackPanel row || row.Children.Count == 0 || row.Children[0] is not Grid)
                throw new InvalidOperationException("Sidebar icon smoke expected custom SVG host as the first menu element.");
            if (!button.IsEnabled || !button.IsHitTestVisible || row.IsHitTestVisible)
                throw new InvalidOperationException($"Sidebar hit-test invariant broken for {section}: enabled={button.IsEnabled} buttonHit={button.IsHitTestVisible} childHit={row.IsHitTestVisible}.");
            if (button.ClickMode != ClickMode.Release)
                throw new InvalidOperationException($"Sidebar click mode invariant broken for {section}: {button.ClickMode}.");
            // New sidebar buttons must be born at the final geometry. A
            // post-construction resize costs native layout work for all 21
            // elements and can cause a visibly inconsistent first frame.
            if (row.Children.Count < 2 || row.Children[0] is not Grid iconHost ||
                row.Children[1] is not TextBlock navLabel ||
                iconHost.Children.Count < 2 || iconHost.Children[1] is not Image svgIcon ||
                iconHost.Width != 30 || iconHost.Height != 30 ||
                svgIcon.Width != 28 || svgIcon.Height != 28 ||
                button.MinHeight != (_darkTheme ? 48 : 36) ||
                button.CornerRadius.TopLeft != (_darkTheme ? 20 : 16) ||
                button.Padding.Top != (_darkTheme ? 6 : 3) ||
                row.Spacing != (_darkTheme ? 11 : 9) ||
                navLabel.Tag is not string { Length: > 0 } fontTag ||
                fontTag != "UiNavigationSize" ||
                navLabel.FontSize != UiFontSize("UiNavigationSize") ||
                navLabel.MaxWidth != (_darkTheme ? 122 : 112))
                throw new InvalidOperationException($"Sidebar final-layout invariant broken for {section}.");
            string expectedTitle = items.First(x => x.Section == section).Title;
            if (Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button) != expectedTitle ||
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(button) != "sidebar-" + section)
                throw new InvalidOperationException($"Sidebar UIAutomation identity missing or incorrect for {section}.");
            bool selected = string.Equals(section, _section, StringComparison.OrdinalIgnoreCase);
            if ((button.BorderThickness.Left > 0) != selected)
                throw new InvalidOperationException($"Sidebar initial selection border mismatch for {section}.");
            if (!selected && (button.Shadow != null || button.Translation.Z != 0))
                throw new InvalidOperationException($"Sidebar inactive button retained shadow/translation: {section}.");
            assets.Add(SidebarIconName(section));
        }
        int expectedUniqueAssets = items.Select(x => SidebarIconName(x.Section)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (assets.Count != expectedUniqueAssets)
            throw new InvalidOperationException($"Sidebar icon coverage mismatch: {assets.Count}/{expectedUniqueAssets} unique assets for {expectedSidebarItems} sections.");
        if (!ReferenceEquals(SidebarIconSource("gpu"), SidebarIconSource("gpu")) ||
            !ReferenceEquals(SidebarIconSource("network"), SidebarIconSource("network")) ||
            !ReferenceEquals(SidebarIconSource("gpu"), SectionIconSource("gpu")) ||
            !ReferenceEquals(SidebarIconSource("overview"), SectionIconSource("overview")))
            throw new InvalidOperationException("Shared SVG source cache did not reuse image sources across sidebar/section surfaces.");

        foreach (string asset in HardwareIconMap.Values.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "SidebarIcons", asset + ".svg");
            if (!System.IO.File.Exists(path))
                throw new InvalidOperationException("Mapped icon asset is missing: " + asset + ".svg");
        }
        if (!ReferenceEquals(SectionIconSource("activity"), SectionIconSource("overview")) ||
            !ReferenceEquals(SectionIconSource("restore"), SectionIconSource("update")))
            throw new InvalidOperationException("Utility icon alias/source cache mismatch.");

        LogService.Info($"SIDEBAR_DEFERRED_SMOKE_OK uniqueAssets={assets.Count} sections={expectedSidebarItems} style=CustomSvg sourceCache=true utilityAssetsVerified=true hitTestOwner=button clickMode=release");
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
