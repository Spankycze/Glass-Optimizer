using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task ShowChangelogPopupBuildPhaseAsync(BundledChangelogIndex indexed, IReadOnlyList<BundledChangelogIndexEntry> all)
    {
        IReadOnlyList<BundledChangelogIndexEntry> filtered = all;
        int page = 0;
        var text = new TextBlock
        {
            FontSize = 11.5,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        var heading = new TextBlock
        {
            Text = "Kompletní historie změn aplikace",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush()
        };
        var search = new TextBox
        {
            PlaceholderText = "Hledat verzi nebo název změny…",
            MaxWidth = 510
        };
        var previous = new Button { Content = "← Novější" };
        var next = new Button { Content = "Starší →" };
        var position = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = TextSecondaryBrush(),
            FontSize = 11
        };
        void Refresh()
        {
            int pages = Math.Max(1, (filtered.Count + ChangelogPageSize - 1) / ChangelogPageSize);
            page = Math.Clamp(page, 0, pages - 1);
            text.Text = indexed.FormatPage(filtered, page, ChangelogPageSize);
            position.Text = $"Strana {page + 1}/{pages} · {filtered.Count} verzí";
            previous.IsEnabled = page > 0;
            next.IsEnabled = page + 1 < pages;
        }
        previous.Click += (_, _) => { page--; Refresh(); };
        next.Click += (_, _) => { page++; Refresh(); };
        search.TextChanged += (_, _) =>
        {
            string term = search.Text.Trim();
            filtered = term.Length == 0 ? all :
                all.Where(s => s.Title.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            page = 0;
            Refresh();
        };
        var navigation = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { previous, position, next }
        };
        var host = new StackPanel { Spacing = 10 };
        host.Children.Add(heading);
        host.Children.Add(search);
        host.Children.Add(navigation);
        host.Children.Add(text);
        Refresh();
        await ShowStyledContentAsync(
            "Changelog", "Historie verzí, oprav, optimalizací a UI změn.",
            host, "Zavřít");
    }
}

