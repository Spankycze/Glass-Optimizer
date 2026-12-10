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

    private static async Task<IReadOnlyList<InstalledAppInfo>> RefreshDetailFromFreshSummaryTailPhaseAsync(CancellationToken token, int generation, IReadOnlyList<InstalledAppInfo> summary, Dictionary<string, string?> persistedLogos, InstalledAppInfo[] detailed, int resolved, List<int>? missing, long summaryMs, System.Diagnostics.Stopwatch sw)
    {
        const int MaxIncrementalMissingLogos = 8;
        if (missing is { Count: > MaxIncrementalMissingLogos })
        {
            LogService.Info("debloat", $"DEBLOAT_DETAIL_FAST_FALLBACK reason=coverage missing={missing.Count} summaryMs={summaryMs}");
            return await Task.Run(() => Scan(token, includeLogos: true, generation), token).ConfigureAwait(false);
        }

        if (missing is { Count: > 0 })
        {
            var updatedLogos = new Dictionary<string, string?>(persistedLogos, StringComparer.OrdinalIgnoreCase);
            foreach (int i in missing)
            {
                token.ThrowIfCancellationRequested();
                var app = summary[i];
                var pkg = FindRegisteredPackage(app.PackageFullName, allUsers: false, includeDetails: true);
                string? logo = null;
                if (pkg is { } found)
                {
                    if (found.InstalledRoot is not null &&
                        TryRebasePersistedLogo(app.PackageName, app.PackageFullName, found.InstalledRoot, updatedLogos, out var rebased))
                    {
                        logo = rebased;
                    }
                    else
                    {
                        logo = ResolveLogo(found.InstalledRoot, found.LogoRelativePath);
                    }
                }
                if (!string.IsNullOrWhiteSpace(logo)) resolved++;
                LogoPathCache.Set(app.PackageFullName, logo);
                updatedLogos[app.PackageFullName] = logo;
                detailed[i] = app with { LogoPath = logo };
            }
            lock (PersistentLogoMapLock)
                _persistentLogoMapMemory = new Dictionary<string, string?>(updatedLogos, StringComparer.OrdinalIgnoreCase);
            UserScopedCacheService.Write(PersistentLogoMapKey, updatedLogos);
        }

        PublishCache(detailed, includeLogos: true, generation);
        LogService.Info("debloat",
            $"DEBLOAT_DETAIL_FAST_REFRESH count={detailed.Length} logos={resolved} incremental={missing?.Count ?? 0} summaryMs={summaryMs} totalMs={sw.ElapsedMilliseconds}");
        return detailed;
    }
}

