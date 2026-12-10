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
    private static IReadOnlyList<InstalledAppInfo> Scan(CancellationToken token, bool includeLogos, int generation)
    {
        var (result, persistentLogos, currentPackageFullNames, metadata, logos, logoCacheHits, logoRebaseHits, logoCacheMisses, sw) = ScanInventoryPhase(token, includeLogos);
        ScanBuildRowsPhase(token, includeLogos, metadata, logos, result, currentPackageFullNames);
        // The row identity is the full package name, which is what the removal
        // list and its keep-selection are keyed by. Collapsing on the package
        // name hid a second architecture or version of the same app, and the
        // removal dialog could not offer what the inventory had dropped.
        var final = result.GroupBy(x => x.PackageFullName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First()).OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();

        if (includeLogos && persistentLogos != null && currentPackageFullNames != null)
        {
            foreach (string stale in persistentLogos.Keys.Where(x => !currentPackageFullNames.Contains(x)).ToArray())
                persistentLogos.Remove(stale);
            lock (PersistentLogoMapLock)
                _persistentLogoMapMemory = new Dictionary<string, string?>(persistentLogos, StringComparer.OrdinalIgnoreCase);
            UserScopedCacheService.Write(PersistentLogoMapKey, persistentLogos);
        }

        PublishCache(final, includeLogos, generation);
        LogService.Info("debloat", $"Installed-app local inventory logos={includeLogos} count={final.Count} logoCache={persistentLogos?.Count ?? 0} logoHits={logoCacheHits} logoRebaseHits={logoRebaseHits} logoMisses={logoCacheMisses} ms={sw.ElapsedMilliseconds}");
        return final;
    }

    // Parallelism is bounded so the inventory cannot crowd out the startup work
    // that runs alongside it: six readers measured 3,4x on the summary scan and
    // 1,8x on the detail refresh in the same build, with identical output.

    private readonly record struct PackageMetadata(
        bool Skipped,
        string Name,
        string FullName,
        string FamilyName,
        string DisplayName,
        string PublisherDisplayName,
        string PublisherId,
        Exception? Failure);

    private static PackageMetadata[] ReadMetadata(List<Package> packages, CancellationToken token)
    {
        var metadata = new PackageMetadata[packages.Count];
        Parallel.For(0, packages.Count,
            new ParallelOptions { MaxDegreeOfParallelism = MetadataReaders, CancellationToken = token },
            index => metadata[index] = ReadMetadata(packages[index]));
        return metadata;
    }

    private static PackageMetadata ReadMetadata(Package p)
    {
        try
        {
            if (p.IsFramework || p.IsResourcePackage)
                return new PackageMetadata(true, "", "", "", "", "", "", null);
            PackageId id = p.Id;
            string name = id.Name;
            return new PackageMetadata(false, name, id.FullName, id.FamilyName,
                ReadDisplayName(p, id.FullName), p.PublisherDisplayName, id.PublisherId, null);
        }
        catch (Exception ex)
        {
            string seen = "";
            try { seen = p.Id.Name; } catch { }
            return new PackageMetadata(false, seen, "", "", "", "", "", ex);
        }
    }

    // The repository caches the name the shell shows for a package: store apps get
    // the literal text, system apps get the shell's indirect grammar, which the
    // native resolver expands in one call. A cached answer that still names a
    // resource, or that the resolver refused, stays on the projection — showing a
    // raw identifier would be worse than paying for the resource map.

    private static string ReadDisplayName(Package package, string fullName)
    {
        string? cached = TryRepositoryValue(fullName, "DisplayName");
        if (cached is not null && cached.StartsWith('@', StringComparison.Ordinal))
            cached = RustNativeCore.TryResolveIndirectString(cached);
        return cached is null || string.IsNullOrWhiteSpace(cached) ||
            cached.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
            ? package.DisplayName : cached;
    }

    private static bool IsMicrosoftPackageName(string name) =>
        name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("MicrosoftWindows.", StringComparison.OrdinalIgnoreCase);

    private static DebloatCategory Classify(string name, bool protectedApp)
    {
        if (protectedApp) return DebloatCategory.System;
        if (RustNativeCore.TryClassifyInstalledApp(name, out int nativeCategory))
            return (DebloatCategory)nativeCategory;
        if (name.Contains("Xbox", StringComparison.OrdinalIgnoreCase) || name.Contains("Solitaire", StringComparison.OrdinalIgnoreCase)) return DebloatCategory.Gaming;
        if (name.Contains("Zune", StringComparison.OrdinalIgnoreCase) || name.Contains("Clipchamp", StringComparison.OrdinalIgnoreCase)) return DebloatCategory.Media;
        if (name.Contains("Teams", StringComparison.OrdinalIgnoreCase) || name.Contains("People", StringComparison.OrdinalIgnoreCase)) return DebloatCategory.Communication;
        if (name.Contains("DevHome", StringComparison.OrdinalIgnoreCase) || name.Contains("PowerAutomate", StringComparison.OrdinalIgnoreCase)) return DebloatCategory.Tools;
        if (IsMicrosoftPackageName(name)) return DebloatCategory.MicrosoftExtras;
        return DebloatCategory.ThirdParty;
    }
}
