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

    private void RunSidebarDeferredChecksPhase()
    {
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
}

