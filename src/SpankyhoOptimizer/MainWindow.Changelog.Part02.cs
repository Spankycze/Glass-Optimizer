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
    private IReadOnlyList<ChangelogPreviewEntry> LoadChangelogPreview(int count = 4)
    {
        int limit = Math.Max(1, count);
        lock (_changelogPreviewLock)
        {
            var file = new FileInfo(ChangelogPath);
            bool exists = file.Exists;
            DateTime stamp = exists ? file.LastWriteTimeUtc : DateTime.MinValue;
            long bytes = exists ? file.Length : -1;
            if (_changelogPreviewCache is { } cached &&
                _changelogPreviewStampUtc == stamp &&
                _changelogPreviewBytes == bytes &&
                _changelogPreviewCount == limit)
                return cached;

            var result = BundledChangelogParser.NewestPreviewFromFile(ChangelogPath, limit)
                .Select(s => new ChangelogPreviewEntry(s.Title, s.Detail))
                .ToArray();
            _changelogPreviewCache = result;
            _changelogPreviewStampUtc = stamp;
            _changelogPreviewBytes = bytes;
            _changelogPreviewCount = limit;
            _changelogPreviewCacheMisses++;
            return result;
        }
    }

    // Render at most one page into WinUI rather than feeding the entire
    // multi-megabyte developer history into one TextBlock.
    private static string FormatChangelogPage(
        IReadOnlyList<BundledChangelogSection> sections, int page,
        int pageSize = ChangelogPageSize)
    {
        if (sections.Count == 0) return "Historie změn není dostupná.";
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        int lastPage = (sections.Count - 1) / pageSize;
        int first = Math.Clamp(page, 0, lastPage) * pageSize;
        return string.Join(Environment.NewLine + Environment.NewLine,
            sections.Skip(first).Take(pageSize).Select(
                section => "## " + section.Title + Environment.NewLine + section.Body));
    }

    private async Task ShowChangelogPopupAsync()
    {
        // Only an uncached changelog index needs parsing off the UI dispatcher.
        BundledChangelogIndex indexed;
        try { indexed = await Task.Run(() => BundledChangelogIndex.OpenCached(ChangelogPath)); }
        catch (IOException ex)
        {
            LogService.Error("overview", "Indexed changelog load failed", ex);
            indexed = BundledChangelogIndex.Empty(ChangelogPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogService.Error("overview", "Indexed changelog load failed", ex);
            indexed = BundledChangelogIndex.Empty(ChangelogPath);
        }
        catch (System.Security.SecurityException ex)
        {
            LogService.Error("overview", "Indexed changelog load failed", ex);
            indexed = BundledChangelogIndex.Empty(ChangelogPath);
        }
        IReadOnlyList<BundledChangelogIndexEntry> all = indexed.Sections;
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

    private async Task RefreshOverviewChangelogRowsAsync(CancellationToken token)
    {
        try
        {
            var rows = _overviewHistoryRows;
            var versions = _overviewHistoryTimes;
            var caption = _overviewChangelogCaption;
            if (rows == null || versions == null || caption == null) return;
            var items = await Task.Run(() => LoadChangelogPreview(4), token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || _section != "overview" || !ReferenceEquals(rows, _overviewHistoryRows) || !ReferenceEquals(versions, _overviewHistoryTimes) || !ReferenceEquals(caption, _overviewChangelogCaption)) return;

                SetOverviewTextIfChanged(caption,
                    items.Count == 0 ? "Changelog je prázdný" : "Otevřít kompletní historii →");

                for (int i = 0; i < Math.Min(rows.Length, versions.Length); i++)
                {
                    if (i < items.Count)
                    {
                        string title = items[i].Title;
                        string version = ChangelogRowVersionLabel(title);
                        SetOverviewTextIfChanged(versions[i], version);
                        SetOverviewTextIfChanged(rows[i],
                            FormatOverviewInlineChangelogRow(title, items[i].Detail));
                    }
                    else
                    {
                        SetOverviewTextIfChanged(versions[i], "—");
                        SetOverviewTextIfChanged(rows[i], "Bez další historie");
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("overview", "Changelog preview failed", ex);
        }
    }

    private static string FormatOverviewInlineChangelogRow(string title, string? detail)
    {
        string raw = string.IsNullOrWhiteSpace(detail) ? title : detail;
        string cleaned = raw
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("- ACTIVE WORK_PROGRESS -", "•", StringComparison.OrdinalIgnoreCase)
            .Replace("ACTIVE WORK_PROGRESS", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("STRICT VERIFIED RELEASE", "•", StringComparison.OrdinalIgnoreCase)
            .Replace("Real production defect:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        while (cleaned.Contains("  ", StringComparison.Ordinal))
            cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal);
        int openParen = cleaned.IndexOf('(');
        if (openParen > 12)
            cleaned = cleaned[..openParen].TrimEnd(' ', '•', '-', ':');
        return string.IsNullOrWhiteSpace(cleaned) ? title : cleaned;
    }
}
