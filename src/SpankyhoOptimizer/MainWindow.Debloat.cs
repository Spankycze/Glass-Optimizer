using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static DataTemplate DebloatRowTemplate() => UiResourceService.Get<DataTemplate>("DebloatRowLogoTemplateV151");
    private IReadOnlyList<InstalledAppInfo>? _debloatRowsSnapshot;
    private DebloatRowViewModel[]? _debloatRowsCache;
    private CancellationToken _debloatActionToken;
    private Action? _debloatSelectionChanged;

    private DebloatRowViewModel[] GetDebloatRows(IReadOnlyList<InstalledAppInfo> apps)
    {
        if (ReferenceEquals(_debloatRowsSnapshot, apps) && _debloatRowsCache != null) return _debloatRowsCache;
        var rows = apps.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(app => new DebloatRowViewModel(app,
                _debloatKeep.TryGetValue(app.PackageFullName, out var saved) ? saved : app.Protected || !app.Recommended,
                (vm, keep) =>
                {
                    _debloatKeep[vm.Source.PackageFullName] = keep;
                    _debloatSelectionChanged?.Invoke();
                })).ToArray();
        _debloatRowsSnapshot = apps;
        return _debloatRowsCache = rows;
    }

    private static bool AreDebloatSummariesEquivalent(
        IReadOnlyList<InstalledAppInfo> left, IReadOnlyList<InstalledAppInfo> right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
            if (left[i] != right[i]) return false;
        return true;
    }

    internal static void RunDebloatSummaryEqualitySmoke()
    {
        var sample = new InstalledAppInfo(
            "Smoke.A", "Smoke.A_1_x64__test", "Smoke.A_test",
            "App A", "Test publisher", null, false,
            DebloatCategory.ThirdParty, DebloatRisk.Optional, false, "Optional");
        InstalledAppInfo[] first = [sample];
        InstalledAppInfo[] equal = [sample with { }];
        if (!AreDebloatSummariesEquivalent(first, equal) ||
            !AreDebloatSummariesEquivalent(first, first) ||
            AreDebloatSummariesEquivalent(first, Array.Empty<InstalledAppInfo>()) ||
            AreDebloatSummariesEquivalent(first, new[] { sample with { Publisher = "Changed publisher" } }) ||
            AreDebloatSummariesEquivalent(first, new[] { sample with { Recommended = true } }) ||
            AreDebloatSummariesEquivalent(first, new[] { sample with { Protected = true } }))
            throw new InvalidOperationException("Debloat summary equality missed metadata/selection drift.");
        var row = new DebloatRowViewModel(sample, keep: true, (_, _) => { });
        if (row.Remove || row.StateText != "PONECHAT")
            throw new InvalidOperationException("Debloat remove checkbox started inverted.");
        row.Remove = true;
        if (row.Keep || row.StateText != "ODEBRAT")
            throw new InvalidOperationException("Debloat remove checkbox did not invert the keep state.");
        LogService.Info("debloat",
            "DEBLOAT_SUMMARY_EQUALITY_SMOKE_OK unchanged=true publisherChange=true recommendedChange=true protectedChange=true countChange=true");
    }

    private void QueueDebloatRerender(CancellationToken token, int generation, string operation)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "debloat") return;
            InvalidateDebloatPageCache();
            SafeTaskService.Forget(ShowSectionAsync("debloat"), "debloat", operation);
        });
    }

    private async Task LoadDebloatAfterFirstFrameAsync(CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(150, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "debloat")
                return;
            await LoadDebloatAndRefreshAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    private async Task LoadDebloatAndRefreshAsync(CancellationToken token, bool forceRefresh = false)
    {
        int generation = _navigationGeneration;
        try
        {
            if (!forceRefresh)
            {
                bool hydrated = await InstalledAppService.TryWarmDisplaySnapshotAsync(token).ConfigureAwait(false);
                if (hydrated)
                {
                    // The hydrated snapshot is now in memory. Render it once:
                    // BuildDebloatPageAsync schedules one deferred forced scan
                    // when it is stale. Starting another scan here caused two
                    // overlapping inventory requests and duplicate UI rebuilds.
                    if (!token.IsCancellationRequested && _section == "debloat")
                        QueueDebloatRerender(token, generation, "Debloat display-cache rerender");
                    return;
                }
            }

            var cached = forceRefresh ? null : InstalledAppService.TryGetMemorySnapshot(includeLogos: false);
            if (cached == null || InstalledAppService.SummaryNeedsBackgroundRefresh)
                await InstalledAppService.GetInstalledAsync(token, forceRefresh: true, includeLogos: false).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (_section == "debloat")
                QueueDebloatRerender(token, generation, "Debloat inventory rerender");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("Debloat inventory failed", ex); }
    }

    private async Task EnrichDebloatLogosAsync(DebloatRowViewModel[] rows, CancellationToken token)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var detailed = await Task.Run(
                () => InstalledAppService.TryGetFreshSnapshot(includeLogos: true),
                token).ConfigureAwait(false);
            bool persistentHit = detailed != null;
            detailed ??= await InstalledAppService.GetInstalledAsync(token, includeLogos: true).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // SetIconPath raises PropertyChanged for the bound ItemsRepeater rows, so it
            // has to run on the UI thread. From this background continuation every single
            // call threw and was swallowed, which is why production logged applied=0.
            IReadOnlyList<InstalledAppInfo> detailedLogos = detailed;
            int applied = 0;
            await DispatchDeferredUiAsync(
                () => applied = ApplyDebloatLogos(rows, detailedLogos), token).ConfigureAwait(false);
            LogService.Info("performance",
                $"DEBLOAT_LOGO_ENRICH persistentHit={persistentHit} count={detailed.Count} applied={applied} ms={sw.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("debloat", "Deferred logo enrichment failed", ex); }
    }

    private async Task RefreshDebloatDetailsAfterIdleAsync(
        DebloatRowViewModel[] rows,
        IReadOnlyList<InstalledAppInfo> displayedSnapshot,
        CancellationToken token,
        int generation)
    {
        try
        {
            await Task.Delay(650, token);
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "debloat") return;
            await RefreshDebloatDetailsAndUiAsync(rows, displayedSnapshot, token, generation);
        }
        catch (OperationCanceledException) { }
    }

    private async Task RefreshDebloatDetailsAndUiAsync(
        DebloatRowViewModel[] rows,
        IReadOnlyList<InstalledAppInfo> displayedSnapshot,
        CancellationToken token,
        int generation)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var freshSummary = await InstalledAppService.GetInstalledAsync(
                token, forceRefresh: true, includeLogos: false);
            token.ThrowIfCancellationRequested();

            // Package-ID equality alone misses renamed apps, publisher/risk
            // changes and recommended/protected status changes. The scanner
            // emits stable display-name order, so compare complete records.
            // A truly unchanged inventory should not tear down the entire
            // ItemsRepeater and recreate every Debloat row.
            bool inventoryChanged = !AreDebloatSummariesEquivalent(displayedSnapshot, freshSummary);

            if (inventoryChanged)
            {
                LogService.Info("debloat",
                    $"Deferred summary refresh changed inventory old={displayedSnapshot.Count} new={freshSummary.Count} ms={sw.ElapsedMilliseconds}");
                if (generation == _navigationGeneration && _section == "debloat")
                    QueueDebloatRerender(token, generation, "Deferred Debloat inventory rerender");
                return;
            }

            long summaryMs = sw.ElapsedMilliseconds;
            await EnrichDebloatLogosAsync(rows, token);
            LogService.Info("debloat",
                $"Deferred summary refresh unchanged count={freshSummary.Count} summaryMs={summaryMs} totalMs={sw.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("debloat", "Deferred one-pass detail refresh failed", ex); }
    }

    private static int ApplyDebloatLogos(
        DebloatRowViewModel[] rows,
        IReadOnlyList<InstalledAppInfo> detailed)
    {
        var byFullName = new Dictionary<string, string>(detailed.Count, StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, string>(detailed.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < detailed.Count; i++)
        {
            var item = detailed[i];
            if (string.IsNullOrWhiteSpace(item.LogoPath)) continue;
            byFullName.TryAdd(item.PackageFullName, item.LogoPath);
            byName.TryAdd(item.PackageName, item.LogoPath);
        }

        int applied = 0;
        foreach (var row in rows)
        {
            if ((byFullName.TryGetValue(row.Source.PackageFullName, out var logo) ||
                 byName.TryGetValue(row.Source.PackageName, out logo)) &&
                row.SetIconPath(logo))
            {
                applied++;
            }
        }

        LogService.Info("debloat", $"Deferred logo enrichment applied={applied}/{rows.Length} resolved={byFullName.Count}");
        return applied;
    }

}

