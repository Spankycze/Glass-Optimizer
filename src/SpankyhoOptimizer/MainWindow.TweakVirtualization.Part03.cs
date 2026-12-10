using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private UIElement BuildVirtualSectionDashboard(string section)
    {
        if (UseGlassChrome)
        {
            VirtualDashboardMetricRefsBySection.Remove(section);
            // All System groups are deliberately drawn after the first frame.
            // Show the full catalog size immediately so it never looks like
            // the rework removed toggles while deferred groups are queued.
            string purpose = section == "system"
                ? $"{_tweaks.Count} skutečných tweaků • " +
                  $"{_tweaks.Select(GlassSystemGroup).Distinct(StringComparer.OrdinalIgnoreCase).Count()} skupin • " +
                  "všechny skupiny se zobrazují postupně níže"
                : $"{_tweaks.Count} nastavení • soukromí a ochrana dat";
            return BuildNeutralSectionIntro(
                section == "system" ? "Systémové tweaky" : "Soukromí", purpose);
        }
        int total = _tweaks.Count;
        int recommended = 0;
        int loaded = 0;
        int active = 0;
        var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in _tweaks)
        {
            if (tweak.Recommended) recommended++;
            if (tweak.IsLoaded)
            {
                loaded++;
                if (tweak.Current) active++;
            }
            groupNames.Add(tweak.Group);
        }
        int groups = groupNames.Count;

        return BuildVirtualSectionDashboardBuildPhase(section, total, recommended, loaded, active, groups);
    }

    private static bool TryGetDashboardMetricText(FrameworkElement metric, int childIndex, out TextBlock text)
    {
        if (metric is Border { Child: StackPanel stack } &&
            childIndex >= 0 &&
            childIndex < stack.Children.Count &&
            stack.Children[childIndex] is TextBlock found)
        {
            text = found;
            return true;
        }

        text = null!;
        return false;
    }

    private void RefreshVirtualSectionDashboardMetrics(string? section)
    {
        if (string.IsNullOrWhiteSpace(section) ||
            !VirtualDashboardMetricRefsBySection.TryGetValue(section, out var refs))
            return;

        int total = _tweaks.Count;
        int loaded = _tweaks.Count(x => x.IsLoaded);
        int active = _tweaks.Count(x => x.IsLoaded && x.Current);

        // WinUI Text setters invalidate layout even when the dashboard's
        // counts did not change. Most tweak events only update a single row.
        // Avoid four unnecessary dependency-property writes per refresh.
        string readBack = $"{loaded}/{total}";
        string readDetail = loaded < total
            ? "Načítám skutečný stav…"
            : "Načtený skutečný stav";
        string activeValue = loaded == 0 && total > 0 ? "…" : active.ToString();
        string activeDetail = loaded < total
            ? "Načítám skutečný stav…"
            : "Potvrzené hodnoty";
        if (!string.Equals(refs.ReadBackValue.Text, readBack, StringComparison.Ordinal))
            refs.ReadBackValue.Text = readBack;
        if (!string.Equals(refs.ReadBackDetail.Text, readDetail, StringComparison.Ordinal))
            refs.ReadBackDetail.Text = readDetail;
        if (!string.Equals(refs.ActiveValue.Text, activeValue, StringComparison.Ordinal))
            refs.ActiveValue.Text = activeValue;
        if (!string.Equals(refs.ActiveDetail.Text, activeDetail, StringComparison.Ordinal))
            refs.ActiveDetail.Text = activeDetail;
    }

    private static UIElement CreateVirtualGroupHeader(string titleText)
    {
        // Virtualized System/Privacy/Update groups share the same quiet,
        // scan-friendly hierarchy as classic tweak groups. No colored rail.
        var title = new TextBlock
        {
            Text = titleText,
            Tag = "UiGroupTitleSize", FontSize = UiFontSize("UiGroupTitleSize"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        return new Border
        {
            Tag = "virtual-group-heading",
            Margin = new Thickness(0, 6, 0, 5),
            Padding = new Thickness(4, 6, 4, 7),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = SectionBorderBrush(),
            Background = null,
            Child = title
        };
    }

    private static ItemsRepeater CreateVirtualGroupRepeater(List<TweakVirtualRowViewModel> rows, DataTemplate rowTemplate) =>
        new()
        {
            // Configure the layout and template before binding the source.
            // A WinUI ItemsRepeater can otherwise invalidate its initial
            // realization repeatedly while the native control is cold.
            // The final visual tree, styling and source identity are unchanged.
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Layout = new StackLayout { Spacing = UseGlassChrome ? 0 : 6 },
            ItemTemplate = rowTemplate,
            ItemsSource = rows
        };

    private static UIElement CreateVirtualGroupExpander(UIElement header, UIElement content, bool expanded = true)
    {
        if (UseGlassChrome && (_themeSection is "system" or "privacy"))
        {
            var body = new StackPanel { Spacing = 6 };
            body.Children.Add(header);
            body.Children.Add(content);
            return new Border
            {
                Background = GlassPanelBrush(), BorderBrush = GlassEdgeBrush(),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26),
                Padding = new Thickness(20,8,20,8), VerticalAlignment = VerticalAlignment.Top,
                Child = body
            };
        }
        return new Expander
        {
            Header = header, IsExpanded = expanded, Content = content,
            Margin = new Thickness(0,0,0,4), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
    }

    private void ScheduleDeferredVirtualGroups(string section)
    {
        if (!_deferredVirtualStates.TryGetValue(section, out var state) || state.BatchQueued || state.Groups.Count == 0 || state.RowTemplate == null) return;
        int generation = state.Generation;
        state.BatchQueued = true;
        // User-visible rows must not be starved behind startup shell work:
        // at Low priority the first deferred batch waited ~130 ms and all
        // groups ~370 ms after the deferred root (Debug, 3 runs). Normal keeps
        // every batch at <=4 groups / ~3 ms and fills the page in ~30 ms; the
        // remaining titlebar/sidebar cosmetics shift by only that work.
        ScheduleDeferredVirtualGroupsPhase(section, state, generation);
    }
}