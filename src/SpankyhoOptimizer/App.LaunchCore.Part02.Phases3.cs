using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private static async Task RunDebloatCacheSmokeCoreAsyncPhase()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(90));
        var (summary, detail, persisted, instantDetail, warmDetail, logoCount, instantLogoCount, warmLogoCount, refreshPending, refreshStillPendingAfterInstantDetail, refreshCleared, staleDisplay, staleRefreshPending, staleFreshSummary, sw, freshSummaryMs, detailMs, persistentMs, instantDetailMs, warmDetailMs, staleFreshSummaryMs) = await RunDebloatCacheLoadPhaseAsync(cts.Token);
        var (staleDetail, staleDetailHydrateMs, staleRefreshCleared, lazyLogo, lazyLogoMs) = await RunDebloatCacheStalePhaseAsync(cts.Token, sw, warmDetail);
        if (summary.Count == 0 || detail.Count == 0 || persisted.Count == 0 || instantDetail.Count == 0 || warmDetail.Count == 0 || staleDisplay.Count == 0 || staleFreshSummary.Count == 0 || staleDetail.Count == 0)
            throw new InvalidOperationException("Debloater cache smoke returned an empty inventory.");
        if (logoCount == 0 || instantLogoCount == 0 || warmLogoCount == 0)
            throw new InvalidOperationException("Debloater logo resolver returned zero icons.");
        if (refreshPending)
            throw new InvalidOperationException("Fresh persistent Debloater snapshot incorrectly requested a background refresh.");
        if (refreshStillPendingAfterInstantDetail)
            throw new InvalidOperationException("Instant Debloater detail hydration incorrectly requested a background refresh.");
        if (!refreshCleared)
            throw new InvalidOperationException("Fresh Debloater detail refresh left refreshPending set.");
        if (!staleRefreshPending)
            throw new InvalidOperationException("Stale Debloater display snapshot did not request a background refresh.");
        if (!staleRefreshCleared)
            throw new InvalidOperationException("Fresh Debloater summary refresh did not clear refreshPending.");
        if (Math.Abs(summary.Count - persisted.Count) > 2 ||
            Math.Abs(instantDetail.Count - persisted.Count) > 2 ||
            Math.Abs(warmDetail.Count - persisted.Count) > 2 ||
            Math.Abs(staleFreshSummary.Count - persisted.Count) > 2 ||
            Math.Abs(staleDetail.Count - persisted.Count) > 2)
            throw new InvalidOperationException($"Debloater cache count mismatch fresh={summary.Count} persisted={persisted.Count} instant={instantDetail.Count} warmDetail={warmDetail.Count} staleSummary={staleFreshSummary.Count} staleDetail={staleDetail.Count}.");
        if (Math.Abs(logoCount - instantLogoCount) > 2 || Math.Abs(logoCount - warmLogoCount) > 2)
            throw new InvalidOperationException($"Debloater persistent logo cache mismatch cold={logoCount} instant={instantLogoCount} warm={warmLogoCount}.");
        if (string.IsNullOrWhiteSpace(lazyLogo) || !File.Exists(lazyLogo))
            throw new InvalidOperationException("Debloater lazy persistent-logo lookup did not return a valid file.");

        LogService.Info($"DEBLOAT_CACHE_SMOKE_OK summary={summary.Count} detail={detail.Count} logos={logoCount} instantDetail={instantDetail.Count} instantLogos={instantLogoCount} warmLogos={warmLogoCount} staleSummary={staleFreshSummary.Count} staleDetail={staleDetail.Count} freshSummaryMs={freshSummaryMs} detailMs={detailMs} persistentMs={persistentMs} instantDetailMs={instantDetailMs} warmDetailMs={warmDetailMs} staleFreshSummaryMs={staleFreshSummaryMs} staleDetailHydrateMs={staleDetailHydrateMs} lazyLogoMs={lazyLogoMs}");
    }
}

