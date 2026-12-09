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

    private static bool TryRebasePersistedLogo(
        string packageName,
        string currentFullName,
        string currentRoot,
        IReadOnlyDictionary<string, string?> persistentLogos,
        out string? rebasedPath)
    {
        rebasedPath = null;
        if (string.IsNullOrWhiteSpace(currentRoot)) return false;
        string prefix = packageName + "_";

        foreach (var pair in persistentLogos)
        {
            if (string.Equals(pair.Key, currentFullName, StringComparison.OrdinalIgnoreCase) ||
                !pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(pair.Value))
                continue;

            string oldPath = pair.Value!;
            int rootIndex = oldPath.IndexOf(pair.Key, StringComparison.OrdinalIgnoreCase);
            if (rootIndex < 0) continue;
            int relativeStart = rootIndex + pair.Key.Length;
            while (relativeStart < oldPath.Length &&
                   (oldPath[relativeStart] == Path.DirectorySeparatorChar ||
                    oldPath[relativeStart] == Path.AltDirectorySeparatorChar))
                relativeStart++;
            if (relativeStart >= oldPath.Length) continue;

            string candidate = Path.Combine(currentRoot, oldPath[relativeStart..]);
            if (!File.Exists(candidate)) continue;
            rebasedPath = candidate;
            return true;
        }

        return false;
    }

    internal static void RunLogoRebaseSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(), "SpankyLogoRebaseSmoke-" + Guid.NewGuid().ToString("N"));
        const string packageName = "Smoke.App";
        const string oldFullName = "Smoke.App_1.0.0.0_x64__smoke";
        const string currentFullName = "Smoke.App_2.0.0.0_x64__smoke";
        string currentRoot = Path.Combine(root, currentFullName);
        string currentLogo = Path.Combine(currentRoot, "Assets", "Logo.targetsize-48.png");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(currentLogo)!);
            File.WriteAllBytes(currentLogo, new byte[] { 1, 2, 3, 4 });
            var persisted = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                [oldFullName] = Path.Combine(root, oldFullName, "Assets", "Logo.targetsize-48.png")
            };
            if (!TryRebasePersistedLogo(packageName, currentFullName, currentRoot, persisted, out var rebased) ||
                !string.Equals(rebased, currentLogo, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Installed-app logo rebase smoke failed.");
            LogService.Info("DEBLOAT_LOGO_REBASE_SMOKE_OK");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    public static Task<string?> GetLogoPathAsync(string packageFullName, CancellationToken token = default)
    {
        if (LogoPathCache.TryGet(packageFullName, out var cached))
        {
            if (cached == null || File.Exists(cached))
                return Task.FromResult(cached);
        }

        if (TryGetPersistedLogoPath(packageFullName, out var persisted))
        {
            LogoPathCache.Set(packageFullName, persisted);
            return Task.FromResult(persisted);
        }

        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var package = FindRegisteredPackage(packageFullName, allUsers: false, includeDetails: true);
                string? resolved = package is not { } actualPackage
                    ? null
                    : ResolveLogo(actualPackage.InstalledRoot, actualPackage.LogoRelativePath);
                LogoPathCache.Set(packageFullName, resolved);
                StorePersistedLogoPath(packageFullName, resolved);
                return resolved;
            }
            catch { return null; }
        }, token);
    }

    private static bool TryGetPersistedLogoPath(string packageFullName, out string? path)
    {
        lock (PersistentLogoMapLock)
        {
            _persistentLogoMapMemory ??= LoadPersistentLogoMap();
            if (!_persistentLogoMapMemory.TryGetValue(packageFullName, out path))
                return false;

            if (path == null || File.Exists(path))
                return true;

            _persistentLogoMapMemory.Remove(packageFullName);
            path = null;
            return false;
        }
    }

    private static Dictionary<string, string?> LoadPersistentLogoMap()
    {
        if (UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                PersistentLogoMapKey, PersistentLogoMapTtl, out var persisted) &&
            persisted != null)
            return new Dictionary<string, string?>(persisted, StringComparer.OrdinalIgnoreCase);

        return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    }

    private static void StorePersistedLogoPath(string packageFullName, string? path)
    {
        Dictionary<string, string?> snapshot;
        lock (PersistentLogoMapLock)
        {
            _persistentLogoMapMemory ??= LoadPersistentLogoMap();
            _persistentLogoMapMemory[packageFullName] = path;
            snapshot = new Dictionary<string, string?>(_persistentLogoMapMemory, StringComparer.OrdinalIgnoreCase);
        }
        UserScopedCacheService.Write(PersistentLogoMapKey, snapshot);
    }

    // One exact package identity is answered directly by the deployment API,
    // so nothing here has to enumerate every package of every user to prove
    // the state of one of them. Measured on 298 identities (124 machine-wide
    // registrations, all 207 AppModel Repository keys including the 94 whose
    // package is not registered any more, and 80 version-bumped names that
    // never existed): zero verdict differences against the full enumeration,
    // 232 us per lookup against 32,6 ms for the machine-wide enumeration.

    internal static void ClearPersistentLogoCacheForSmoke()
    {
        lock (PersistentLogoMapLock) _persistentLogoMapMemory = null;
        UserScopedCacheService.Remove(PersistentLogoMapKey);
    }

    private static string? ResolveLogo(string? root, string? relative)
    {
        if (RustNativeCore.TryResolveInstalledAppLogo(root, relative, out string? nativePath))
            return nativePath;
        try
        {
            if (string.IsNullOrWhiteSpace(root)) return null;
            if (!string.IsNullOrWhiteSpace(relative))
            {
                string rel = Uri.UnescapeDataString(relative).Replace('/', Path.DirectorySeparatorChar);
                string candidate = Path.Combine(root, rel);
                if (File.Exists(candidate)) return candidate;

                string? directory = Path.GetDirectoryName(candidate);
                string extension = Path.GetExtension(candidate);
                string stem = Path.GetFileNameWithoutExtension(candidate);
                if (!string.IsNullOrWhiteSpace(directory) &&
                    !string.IsNullOrWhiteSpace(stem) && Directory.Exists(directory))
                {
                    string? resolved = Directory.EnumerateFiles(directory, stem + "*" + extension, SearchOption.TopDirectoryOnly)
                        .Select(path => new { Path = path, Score = LogoVariantScore(path) })
                        .OrderByDescending(x => x.Score)
                        .ThenBy(x => x.Path.Length)
                        .Select(x => x.Path)
                        .FirstOrDefault();
                    if (resolved is not null) return resolved;
                }
            }
            return TryConventionalLogoPath(root);
        }
        catch { return TryConventionalLogoPath(root); }
    }

    private static string? TryConventionalLogoPath(string root)
    {
        string[] candidates =
        {
            "assets\\icon.png",
            "assets\\Square44x44Logo.targetsize-48_altform-unplated.png",
            "assets\\Square44x44Logo.targetsize-44_altform-unplated.png",
            "assets\\Square150x150Logo.scale-200.png",
            "assets\\StoreLogo.scale-200.png",
            "assets\\StoreLogo.png",
            "assets\\Square44x44Logo.png",
            "assets\\Square150x150Logo.png"
        };
        foreach (string relative in candidates)
        {
            try
            {
                string path = Path.Combine(root, relative);
                if (File.Exists(path)) return path;
            }
            catch { }
        }
        return null;
    }

    private static int LogoVariantScore(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        int score = 0;
        if (name.Contains("altform-unplated", StringComparison.OrdinalIgnoreCase)) score += 120;
        if (name.Contains("targetsize-48", StringComparison.OrdinalIgnoreCase)) score += 520;
        else if (name.Contains("targetsize-44", StringComparison.OrdinalIgnoreCase)) score += 510;
        else if (name.Contains("targetsize-64", StringComparison.OrdinalIgnoreCase)) score += 500;
        else if (name.Contains("targetsize-32", StringComparison.OrdinalIgnoreCase)) score += 490;
        else if (name.Contains("scale-200", StringComparison.OrdinalIgnoreCase)) score += 440;
        else if (name.Contains("scale-150", StringComparison.OrdinalIgnoreCase)) score += 430;
        else if (name.Contains("scale-125", StringComparison.OrdinalIgnoreCase)) score += 420;
        else if (name.Contains("scale-100", StringComparison.OrdinalIgnoreCase)) score += 410;
        else if (name.Contains("targetsize-", StringComparison.OrdinalIgnoreCase)) score += 360;
        else if (name.Contains("scale-", StringComparison.OrdinalIgnoreCase)) score += 320;
        if (name.Contains("contrast-", StringComparison.OrdinalIgnoreCase)) score -= 40;
        return score;
    }

    // Two publisher namespaces belong to Windows itself. Kept identical to the
    // native grouping rule so the fallback cannot label a shell component as
    // third-party software the native core files under Microsoft extras.
}
