using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

// Bounded retention of heavyweight off-screen WinUI page trees. Never evict
// the currently attached page or the destination of an in-flight navigation.
// The caller invokes this only when the GUI's own working set is elevated;
// ordinary warm navigation keeps every existing page cache behavior.
internal readonly record struct UiPageCacheBudgetEntry(string Section, DateTime LastUsedUtc);

internal static class UiPageCacheBudgetPolicy
{
    internal const long PressureWorkingSetBytes = 256L * 1024 * 1024;
    internal const int MaxHeavyPages = 5;
    internal const int MaxEvictionsPerNavigation = 2;

    internal static string[] SelectEvictions(
        IReadOnlyList<UiPageCacheBudgetEntry> present,
        string currentSection,
        string targetSection,
        int maxPages = MaxHeavyPages,
        int maxEvictions = MaxEvictionsPerNavigation) =>
        RustNativeCore.PageCacheEvictions(present, currentSection, targetSection, maxPages, maxEvictions);
}
