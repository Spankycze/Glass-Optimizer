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
    private sealed record ChangelogPreviewEntry(string Title, string Detail);

    private string ChangelogPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Changelog.md");

    private static string ChangelogRowVersionLabel(string title)
    {
        int dash = title.IndexOf('\u2014');
        return dash > 0 ? title[..dash].Trim() : title;
    }

    private string LoadBundledChangelog()
    {
        try
        {
            return File.Exists(ChangelogPath)
                ? File.ReadAllText(ChangelogPath, Encoding.UTF8)
                : "Changelog není v této sestavě dostupný.";
        }
        catch (IOException ex)
        {
            LogService.Error("overview", "Changelog load failed", ex);
            return "Changelog se nepodařilo načíst.";
        }
        catch (UnauthorizedAccessException ex)
        {
            LogService.Error("overview", "Changelog load failed", ex);
            return "Changelog se nepodařilo načíst.";
        }
        catch (System.Security.SecurityException ex)
        {
            LogService.Error("overview", "Changelog load failed", ex);
            return "Changelog se nepodařilo načíst.";
        }
    }

    // Keep only the tiny four-row Overview preview, never the ~1.4 MB history.
    // A file timestamp + size guard makes a published changelog update visible
    // on the next navigation; concurrent Overview refreshes share one parse.
    private readonly object _changelogPreviewLock = new();
    private ChangelogPreviewEntry[]? _changelogPreviewCache;
    private DateTime _changelogPreviewStampUtc;
    private long _changelogPreviewBytes = -2;
    private int _changelogPreviewCount;
    private int _changelogPreviewCacheMisses;


    private const int ChangelogPageSize = 8;


    internal string RunChangelogPagingPolicySmoke()
    {
        var sections = BundledChangelogParser.NewestFirst(LoadBundledChangelog());
        if (sections.Count == 0 || sections[0].ReleaseVersion == null)
            throw new InvalidOperationException("Changelog has no released versions.");
        Version assemblyVersion = typeof(MainWindow).Assembly.GetName().Version
            ?? throw new InvalidOperationException("Assembly has no version.");
        if (sections[0].ReleaseVersion > assemblyVersion)
            throw new InvalidOperationException("Changelog is newer than the current assembly.");
        int pages = (sections.Count + ChangelogPageSize - 1) / ChangelogPageSize;
        int visible = 0;
        for (int index = 0; index < pages; index++)
            visible += Math.Min(ChangelogPageSize, sections.Count - index * ChangelogPageSize);
        if (visible != sections.Count || pages < 1)
            throw new InvalidOperationException("Changelog paging loses historical releases.");
        string newest = FormatChangelogPage(sections, 0);
        string oldest = FormatChangelogPage(sections, pages - 1);
        if (!newest.Contains(sections[0].Title, StringComparison.Ordinal) ||
            !oldest.Contains(sections[^1].Title, StringComparison.Ordinal) ||
            (pages > 1 && newest.Contains(sections[^1].Title, StringComparison.Ordinal)))
            throw new InvalidOperationException("Changelog page boundary or order is incorrect.");
        // Release gate: the indexed popup must preserve every visible page,
        // not just the newest one. Run against the authoritative legacy
        // parser without introducing a second production history cache.
        var indexedHistory = BundledChangelogIndex.Open(ChangelogPath);
        if (indexedHistory.Sections.Count != sections.Count)
            throw new InvalidOperationException("Indexed changelog lost historical sections.");
        for (int p = 0; p < pages; p++)
        {
            string expectedPage = FormatChangelogPage(sections, p);
            string actualPage = indexedHistory.FormatPage(indexedHistory.Sections, p, ChangelogPageSize);
            if (!string.Equals(expectedPage, actualPage, StringComparison.Ordinal))
                throw new InvalidOperationException($"Indexed changelog mismatch at page {p + 1}.");
        }
        foreach (string term in new[] { "15.4.", "Windows", "GPU", "privacy", "nonexistent-zzzzz" })
        {
            var oldFiltered = sections.Where(s =>
                s.Title.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            var newFiltered = indexedHistory.Sections.Where(s =>
                s.Title.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (oldFiltered.Length != newFiltered.Length)
                throw new InvalidOperationException($"Indexed changelog search count mismatch: {term}");
            int filteredPages = (oldFiltered.Length + ChangelogPageSize - 1) / ChangelogPageSize;
            for (int p = 0; p < Math.Max(1, filteredPages); p++)
                if (!string.Equals(FormatChangelogPage(oldFiltered, p),
                        indexedHistory.FormatPage(newFiltered, p, ChangelogPageSize),
                        StringComparison.Ordinal))
                    throw new InvalidOperationException($"Indexed changelog search mismatch: {term} page {p + 1}");
        }
        LogService.Info("performance", $"CHANGELOG_INDEX_PARITY_SMOKE_OK sections={sections.Count} pages={pages} searchQueries=5");
        // Compare the bounded streaming algorithm against the authoritative
        // full-file semantics (version order, first duplicate, first bullet).
        var expectedPreview = sections.Where(s => s.ReleaseVersion != null)
            .GroupBy(s => s.ReleaseVersion).Select(g => g.First()).Take(4)
            .Select(s => new ChangelogPreviewEntry(s.Title, BundledChangelogParser.PreviewDetail(s)))
            .ToArray();
        var actualPreview = BundledChangelogParser.NewestPreviewFromFile(ChangelogPath, 4)
            .Select(s => new ChangelogPreviewEntry(s.Title, s.Detail)).ToArray();
        if (!expectedPreview.SequenceEqual(actualPreview))
            throw new InvalidOperationException("Streaming changelog preview differs from full parser.");
        LogService.Info("performance", $"CHANGELOG_STREAM_PARITY_SMOKE_OK entries={actualPreview.Length}");
        LogService.Info("performance", RunChangelogPreviewCachePolicySmoke());
        LogService.Info("performance", RunChangelogPopupIndexCachePolicySmoke());
        return $"CHANGELOG_PAGING_SMOKE_OK sections={sections.Count} pages={pages} " +
               $"firstPageChars={newest.Length} completeHistory=true";
    }


}
