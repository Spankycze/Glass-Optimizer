using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class InstalledAppService
{

    private static async Task<IReadOnlyList<InstalledAppInfo>> RefreshDetailFromFreshSummaryAsyncPhase(int generation, CancellationToken token, System.Diagnostics.Stopwatch sw, System.Collections.Generic.IReadOnlyList<InstalledAppInfo> summary, long summaryMs, System.Collections.Generic.Dictionary<string, string?> persistedLogos, InstalledAppInfo[] detailed)
    {
        int resolved = 0;
        List<int>? missing = null;
        for (int i = 0; i < summary.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var app = summary[i];
            if (!persistedLogos.TryGetValue(app.PackageFullName, out var logo) ||
                (logo != null && !File.Exists(logo)))
            {
                missing ??= new List<int>();
                missing.Add(i);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(logo)) resolved++;
            LogoPathCache.Set(app.PackageFullName, logo);
            detailed[i] = app with { LogoPath = logo };
        }

        return await RefreshDetailFromFreshSummaryTailPhaseAsync(token, generation, summary, persistedLogos, detailed, resolved, missing, summaryMs, sw);
    }
}
