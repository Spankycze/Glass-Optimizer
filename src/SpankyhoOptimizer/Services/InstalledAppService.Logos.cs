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
    private readonly record struct LogoPlan(string?[] Paths, int Hits, int Rebases, int Misses);

    // Cache lookups stay serial because they read and write shared state; only the
    // manifest and directory reads of the remaining packages run in parallel, and
    // their results are published back serially in enumeration order.

    private static LogoPlan PlanLogos(
        List<Package>? packages,
        RustNativeCore.InstalledAppRow[] nativeRows,
        PackageMetadata[] metadata,
        Dictionary<string, string?> persistentLogos,
        CancellationToken token)
    {
        var paths = new string?[metadata.Length];
        var pending = new List<int>();
        int hits = 0;

        for (int index = 0; index < metadata.Length; index++)
        {
            PackageMetadata info = metadata[index];
            if (info.Skipped || info.Failure is not null) continue;
            string key = info.FullName;

            if (LogoPathCache.TryGet(key, out var memoryCached) &&
                (memoryCached == null || File.Exists(memoryCached)))
            {
                paths[index] = memoryCached;
                hits++;
                continue;
            }

            if (persistentLogos.TryGetValue(key, out var persisted) &&
                (persisted == null || File.Exists(persisted)))
            {
                LogoPathCache.Set(key, persisted);
                paths[index] = persisted;
                hits++;
                continue;
            }

            pending.Add(index);
        }

        // Reads only: the persistent map is mutated again after this barrier.
        var resolved = new (string? Path, bool Rebased)[pending.Count];
        Parallel.For(0, pending.Count,
            new ParallelOptions { MaxDegreeOfParallelism = MetadataReaders, CancellationToken = token },
            slot =>
            {
                int index = pending[slot];
                PackageMetadata info = metadata[index];
                string? root;
                string? logoRelative;
                if (packages is null)
                {
                    RustNativeCore.InstalledAppRow row = nativeRows[index];
                    root = row.InstalledRoot;
                    logoRelative = row.LogoRelativePath;
                }
                else
                {
                    Package package = packages[index];
                    root = TryInstalledRoot(package, info.FullName);
                    logoRelative = TryPackageLogoRelativePath(package);
                }
                if (root is not null &&
                    TryRebasePersistedLogo(info.Name, info.FullName, root, persistentLogos, out var rebasedPath))
                {
                    resolved[slot] = (rebasedPath, true);
                    return;
                }
                resolved[slot] = (ResolveLogo(root, logoRelative), false);
            });

        int rebases = 0;
        int misses = 0;
        for (int slot = 0; slot < pending.Count; slot++)
        {
            string key = metadata[pending[slot]].FullName;
            string? path = resolved[slot].Path;
            LogoPathCache.Set(key, path);
            persistentLogos[key] = path;
            if (resolved[slot].Rebased)
            {
                hits++;
                rebases++;
            }
            else misses++;
            paths[pending[slot]] = path;
        }

        return new LogoPlan(paths, hits, rebases, misses);
    }

    // The deployment service caches each package's installed root in the per-user
    // AppModel Repository, so one registry point read answers what the projected
    // StorageFolder needs ~1 ms per package to marshal. A cached root is trusted
    // only when it verifiably holds the package manifest — a few packages cache a
    // deployment folder outside the store, and for those the projection stays the
    // authority.

    private static string? TryInstalledRoot(Package package, string fullName) =>
        TryRepositoryRoot(fullName) ?? TryInstalledLocation(package);

    private static string? TryInstalledLocation(Package package)
    {
        try { return package.InstalledLocation.Path; } catch { return null; }
    }

    private static string? TryPackageLogoRelativePath(Package package)
    {
        try { return package.Logo?.LocalPath?.TrimStart('/', '\\'); } catch { return null; }
    }

    private static string? TryRepositoryRoot(string fullName)
    {
        string? root = TryRepositoryValue(fullName, "PackageRootFolder");
        if (root is null) return null;

        try { return File.Exists(Path.Combine(root, "AppxManifest.xml")) ? root : null; }
        catch { return null; }
    }

    // One value from the repository key the deployment service keeps under the
    // exact package full name. Null means the key or the value could not be read,
    // which stays distinct from an empty string the service actually stored.

    private static string? TryRepositoryValue(string fullName, string valueName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return null;

        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Default,
            AppModelRepositoryPackages + "\\" + fullName, valueName);
        if (reading is null) return null;

        RustNativeCore.RegistryValueReading answer = reading.Value;
        return answer.Present && answer.Value is string text ? text : null;
    }


    // One exact package identity is answered directly by the deployment API,
    // so nothing here has to enumerate every package of every user to prove
    // the state of one of them. Measured on 298 identities (124 machine-wide
    // registrations, all 207 AppModel Repository keys including the 94 whose
    // package is not registered any more, and 80 version-bumped names that
    // never existed): zero verdict differences against the full enumeration,
    // 232 us per lookup against 32,6 ms for the machine-wide enumeration.


    // Two publisher namespaces belong to Windows itself. Kept identical to the
    // native grouping rule so the fallback cannot label a shell component as
    // third-party software the native core files under Microsoft extras.
}
