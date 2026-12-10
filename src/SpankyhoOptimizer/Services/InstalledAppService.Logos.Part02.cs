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
}
