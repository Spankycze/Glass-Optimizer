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

    private static (int Hits, int Rebases, int Misses) PlanLogosResolvePhase(List<Package>? packages, RustNativeCore.InstalledAppRow[] nativeRows, PackageMetadata[] metadata, Dictionary<string, string?> persistentLogos, CancellationToken token, List<int> pending, string?[] paths, int hits)
    {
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
        return (hits, rebases, misses);
    }
}

