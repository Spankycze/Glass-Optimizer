using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private static async Task<(IReadOnlyList<InstalledAppInfo> Summary, IReadOnlyList<InstalledAppInfo> Detail, IReadOnlyList<InstalledAppInfo> Persisted, IReadOnlyList<InstalledAppInfo> InstantDetail, IReadOnlyList<InstalledAppInfo> WarmDetail, int LogoCount, int InstantLogoCount, int WarmLogoCount, bool RefreshPending, bool RefreshStillPendingAfterInstantDetail, bool RefreshCleared, IReadOnlyList<InstalledAppInfo> StaleDisplay, bool StaleRefreshPending, IReadOnlyList<InstalledAppInfo> StaleFreshSummary, System.Diagnostics.Stopwatch Sw, long FreshSummaryMs, long DetailMs, long PersistentMs, long InstantDetailMs, long WarmDetailMs, long StaleFreshSummaryMs)> RunDebloatCacheLoadPhaseAsync(System.Threading.CancellationToken token)
    {
        InstalledAppService.InvalidateCache();
        InstalledAppService.ClearPersistentLogoCacheForSmoke();
        InstalledAppService.RunLogoRebaseSmoke();
        MainWindow.RunDebloatSummaryEqualitySmoke();
        SpankyhoOptimizer.ViewModels.DebloatRowViewModel.RunIconUpdatePolicySmoke();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var summary = await InstalledAppService.GetInstalledAsync(token, forceRefresh: true, includeLogos: false);
        long freshSummaryMs = sw.ElapsedMilliseconds;

        sw.Restart();
        var detail = await InstalledAppService.GetInstalledAsync(token, forceRefresh: false, includeLogos: true);
        long detailMs = sw.ElapsedMilliseconds;
        int logoCount = detail.Count(x => !string.IsNullOrWhiteSpace(x.LogoPath));

        InstalledAppService.ClearMemoryCacheForSmoke();
        sw.Restart();
        var persisted = await InstalledAppService.GetInstalledAsync(token, forceRefresh: false, includeLogos: false);
        long persistentMs = sw.ElapsedMilliseconds;
        bool refreshPending = InstalledAppService.SummaryNeedsBackgroundRefresh;

        sw.Restart();
        var instantDetail = InstalledAppService.TryGetFreshSnapshot(includeLogos: true)
            ?? throw new InvalidOperationException("Debloater persistent detail snapshot was not hydrated.");
        long instantDetailMs = sw.ElapsedMilliseconds;
        int instantLogoCount = instantDetail.Count(x => !string.IsNullOrWhiteSpace(x.LogoPath));
        bool refreshStillPendingAfterInstantDetail = InstalledAppService.SummaryNeedsBackgroundRefresh;

        sw.Restart();
        var warmDetail = await InstalledAppService.GetInstalledAsync(token, forceRefresh: true, includeLogos: true);
        long warmDetailMs = sw.ElapsedMilliseconds;
        int warmLogoCount = warmDetail.Count(x => !string.IsNullOrWhiteSpace(x.LogoPath));
        bool refreshCleared = !InstalledAppService.SummaryNeedsBackgroundRefresh;

        int joinsBefore = InstalledAppService.SummaryJoinDetailCountForSmoke;
        InstalledAppService.InvalidateCache();
        var concurrentDetailTask = InstalledAppService.GetInstalledAsync(token, forceRefresh: false, includeLogos: true);
        var concurrentSummaryTask = InstalledAppService.GetInstalledAsync(token, forceRefresh: false, includeLogos: false);
        await Task.WhenAll(concurrentDetailTask, concurrentSummaryTask);
        var concurrentDetail = await concurrentDetailTask;
        var concurrentSummary = await concurrentSummaryTask;
        int joinedDetailFlights = InstalledAppService.SummaryJoinDetailCountForSmoke - joinsBefore;
        if (joinedDetailFlights < 1)
            throw new InvalidOperationException("Debloater summary did not join the active detail inventory flight.");
        if (Math.Abs(concurrentDetail.Count - concurrentSummary.Count) > 2)
            throw new InvalidOperationException($"Debloater joined inventory count mismatch detail={concurrentDetail.Count} summary={concurrentSummary.Count}.");

        UserScopedCacheService.BackdateForSmoke("installed-apps-summary-v2", TimeSpan.FromMinutes(20));
        InstalledAppService.ClearMemoryCacheForSmoke();
        var staleDisplay = InstalledAppService.TryGetDisplaySnapshot()
            ?? throw new InvalidOperationException("Debloater stale display snapshot was not available.");
        var hydratedMemory = InstalledAppService.TryGetMemorySnapshot(includeLogos: false);
        if (!ReferenceEquals(staleDisplay, hydratedMemory))
            throw new InvalidOperationException("Persisted Debloat display snapshot was not published to first-paint memory cache.");
        bool staleRefreshPending = InstalledAppService.SummaryNeedsBackgroundRefresh;
        LogService.Info("debloat", "DEBLOAT_DISPLAY_HYDRATION_SMOKE_OK firstPaintMemory=true staleRefreshPending=" + staleRefreshPending);
        sw.Restart();
        var staleFreshSummary = await InstalledAppService.GetInstalledAsync(
            token, forceRefresh: true, includeLogos: false);
        long staleFreshSummaryMs = sw.ElapsedMilliseconds;
        return (summary, detail, persisted, instantDetail, warmDetail, logoCount, instantLogoCount, warmLogoCount, refreshPending, refreshStillPendingAfterInstantDetail, refreshCleared, staleDisplay, staleRefreshPending, staleFreshSummary, sw, freshSummaryMs, detailMs, persistentMs, instantDetailMs, warmDetailMs, staleFreshSummaryMs);
    }

    private static async Task<(IReadOnlyList<InstalledAppInfo> StaleDetail, long StaleDetailHydrateMs, bool StaleRefreshCleared, string? LazyLogo, long LazyLogoMs)> RunDebloatCacheStalePhaseAsync(System.Threading.CancellationToken token, System.Diagnostics.Stopwatch sw, IReadOnlyList<InstalledAppInfo> warmDetail)
    {
        sw.Restart();
        var staleDetail = InstalledAppService.TryGetFreshSnapshot(includeLogos: true)
            ?? throw new InvalidOperationException("Debloater stale summary refresh did not preserve persistent detail hydration.");
        long staleDetailHydrateMs = sw.ElapsedMilliseconds;
        bool staleRefreshCleared = !InstalledAppService.SummaryNeedsBackgroundRefresh;

        var logoSample = warmDetail.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.LogoPath))
            ?? throw new InvalidOperationException("Debloater persistent-logo smoke found no sample icon.");
        InstalledAppService.ClearMemoryCacheForSmoke();
        sw.Restart();
        string? lazyLogo = await InstalledAppService.GetLogoPathAsync(logoSample.PackageFullName, token);
        long lazyLogoMs = sw.ElapsedMilliseconds;
        return (staleDetail, staleDetailHydrateMs, staleRefreshCleared, lazyLogo, lazyLogoMs);
    }
}

