using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SpicetifyService
{

    private static SpicetifyStatus GetStatusCorePhase(CancellationToken token, string exe, bool installed, string version)
    {
        if (installed)
        {
            long stamp = 0;
            try { stamp = File.GetLastWriteTimeUtc(exe).Ticks; } catch { }
            if (!string.IsNullOrWhiteSpace(_versionCache) && DateTime.UtcNow - _versionCacheAt < TimeSpan.FromMinutes(5))
                version = _versionCache!;
            else if (UserScopedCacheService.TryRead<SpicetifyVersionCachePayload>("spicetify-version-v1", TimeSpan.FromDays(7), out var persisted) &&
                     persisted != null && string.Equals(persisted.ExecutablePath, exe, StringComparison.OrdinalIgnoreCase) && persisted.LastWriteTicks == stamp && !string.IsNullOrWhiteSpace(persisted.Version))
            {
                _versionCache = persisted.Version;
                _versionCacheAt = DateTime.UtcNow;
                version = persisted.Version;
            }
            else
            {
                var values = ReadConfigValues();
                version = values.TryGetValue("with", out string? hint) && !string.IsNullOrWhiteSpace(hint)
                    ? hint.Trim() : "Nainstalováno";
                if (Interlocked.Exchange(ref _versionProbeStarted, 1) == 0)
                    SafeTaskService.Forget(Task.Run(() => ProbeVersionAsync(exe), CancellationToken.None), "spicetify", "Background version probe");
            }
        }

        token.ThrowIfCancellationRequested();
        bool spotify = DetectSpotify();
        bool marketplace = IsMarketplaceReady(installed);
        return new SpicetifyStatus(spotify, installed, marketplace, version, exe, ConfigRoot,
            ListDirectories(ThemesRoot), ListFiles(ExtensionsRoot, "*.js"));
    }
}
