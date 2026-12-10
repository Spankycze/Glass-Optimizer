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

    private static (List<InstalledAppInfo> Result, Dictionary<string, string?>? PersistentLogos, HashSet<string>? CurrentPackageFullNames, PackageMetadata[] Metadata, LogoPlan Logos, int LogoCacheHits, int LogoRebaseHits, int LogoCacheMisses, System.Diagnostics.Stopwatch Sw) ScanInventoryPhase(CancellationToken token, bool includeLogos)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = new List<InstalledAppInfo>();
        Dictionary<string, string?>? persistentLogos = null;
        if (includeLogos)
        {
            if (!UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                    PersistentLogoMapKey, PersistentLogoMapTtl, out persistentLogos) ||
                persistentLogos == null)
            {
                persistentLogos = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            }
            else if (persistentLogos.Comparer != StringComparer.OrdinalIgnoreCase)
            {
                persistentLogos = new Dictionary<string, string?>(persistentLogos, StringComparer.OrdinalIgnoreCase);
            }
        }

        var currentPackageFullNames = includeLogos
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : null;

        // NativeCore owns the complete enumeration and metadata read. A failed
        // or older native path leaves the existing managed reader in charge.
        RustNativeCore.InstalledAppRow[] nativeRows;
        List<Package>? packages = null;
        PackageMetadata[] metadata;
        if (RustNativeCore.TryGetInstalledAppRows(includeLogos, token, out nativeRows))
        {
            metadata = nativeRows.Select(static row => new PackageMetadata(
                false, row.Name, row.FullName, row.FamilyName, row.DisplayName,
                row.PublisherDisplayName, row.PublisherId, null)).ToArray();
        }
        else
        {
            token.ThrowIfCancellationRequested();
            var pm = new PackageManager();
            packages = pm.FindPackagesForUser(string.Empty).ToList();
            metadata = ReadMetadata(packages, token);
        }
        LogoPlan logos = includeLogos
            ? PlanLogos(packages, nativeRows, metadata, persistentLogos!, token)
            : default;
        int logoCacheHits = logos.Hits;
        int logoRebaseHits = logos.Rebases;
        int logoCacheMisses = logos.Misses;
        return (result, persistentLogos, currentPackageFullNames, metadata, logos, logoCacheHits, logoRebaseHits, logoCacheMisses, sw);
    }

    private static void ScanBuildRowsPhase(CancellationToken token, bool includeLogos, PackageMetadata[] metadata, LogoPlan logos, List<InstalledAppInfo> result, HashSet<string>? currentPackageFullNames)
    {
        for (int index = 0; index < metadata.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            PackageMetadata info = metadata[index];
            if (info.Skipped) continue;
            if (info.Failure is { } failure)
            {
                LogService.Error("debloat-scan", $"Package scan failed: {info.Name}", failure);
                continue;
            }

            string name = info.Name;
            string display = string.IsNullOrWhiteSpace(info.DisplayName) ||
                info.DisplayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
                ? name : info.DisplayName;
            string publisher = string.IsNullOrWhiteSpace(info.PublisherDisplayName) ||
                info.PublisherDisplayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
                ? info.PublisherId : info.PublisherDisplayName;
            string? logo = includeLogos ? logos.Paths[index] : null;
            if (includeLogos) currentPackageFullNames!.Add(info.FullName);
            var protectedApp = IsProtectedPackageName(name);
            var category = Classify(name, protectedApp);
            var recommended = !protectedApp && RecommendedNames.Contains(name);
            var risk = protectedApp ? DebloatRisk.Protected : recommended ? DebloatRisk.Safe : IsMicrosoftPackageName(name) ? DebloatRisk.Advanced : DebloatRisk.Optional;
            string reason = protectedApp ? "Kritická součást Windows — odstranění je blokované." : recommended ? "Volitelná aplikace běžně nepotřebná pro základní funkce Windows." : risk == DebloatRisk.Advanced ? "Microsoft balík mimo Recommended — před odstraněním zkontroluj použití." : "Volitelná aplikace třetí strany.";
            result.Add(new InstalledAppInfo(name, info.FullName, info.FamilyName, display, publisher, logo, recommended, category, risk, protectedApp, reason));
        }
    }
}

