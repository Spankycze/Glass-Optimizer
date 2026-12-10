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

public sealed record SpicetifyStatus(
    bool SpotifyInstalled,
    bool SpicetifyInstalled,
    bool MarketplaceInstalled,
    string Version,
    string ExecutablePath,
    string ConfigRoot,
    IReadOnlyList<string> Themes,
    IReadOnlyList<string> Extensions);

public sealed record SpicetifyVersionCachePayload(string ExecutablePath, long LastWriteTicks, string Version);

public static partial class SpicetifyService
{
    static SpicetifyService()
    {
        PersistentHardwareCacheService.Remove("spicetify-version-v1");
    }

    private static string? _versionCache;
    private static DateTime _versionCacheAt;
    private static int _versionProbeStarted;
    private static readonly object StatusCacheLock = new();
    private static SpicetifyStatus? _statusCache;
    private static DateTime _statusCacheAt;
    private static Task<SpicetifyStatus>? _statusInFlight;
    private static int _statusGeneration;

    public static string ConfigRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "spicetify");
    public static string ThemesRoot => Path.Combine(ConfigRoot, "Themes");
    public static string ExtensionsRoot => Path.Combine(ConfigRoot, "Extensions");
    public static string CustomAppsRoot => Path.Combine(ConfigRoot, "CustomApps");
    public static async Task<SpicetifyStatus> GetStatusAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Task<SpicetifyStatus> work;
        lock (StatusCacheLock)
        {
            if (_statusCache != null && DateTime.UtcNow - _statusCacheAt < TimeSpan.FromSeconds(30))
                return _statusCache;

            if (_statusInFlight == null)
            {
                int generation = _statusGeneration;
                var created = Task.Run(() => GetStatusCore(CancellationToken.None));
                _statusInFlight = created;
                _ = ObserveStatusAsync(created, generation);
            }
            work = _statusInFlight;
        }

        return await work.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task ObserveStatusAsync(Task<SpicetifyStatus> created, int generation)
    {
        try
        {
            SpicetifyStatus result = await created.ConfigureAwait(false);
            lock (StatusCacheLock)
            {
                if (generation == _statusGeneration)
                {
                    _statusCache = result;
                    _statusCacheAt = DateTime.UtcNow;
                }
                if (ReferenceEquals(_statusInFlight, created))
                    _statusInFlight = null;
            }
        }
        catch
        {
            lock (StatusCacheLock)
                if (ReferenceEquals(_statusInFlight, created))
                    _statusInFlight = null;
        }
    }

    private static SpicetifyStatus GetStatusCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string exe = ResolveExecutable();
        bool installed = File.Exists(exe);
        string version = "Nenainstalováno";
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

    private static int ClassifyMarketplaceStatus(bool spicetifyInstalled)
    {
        if (!spicetifyInstalled) return RustNativeCore.SpicetifyMarketplaceErrCliMissing;
        string root = Path.Combine(CustomAppsRoot, "marketplace");
        bool dirExists = Directory.Exists(root);
        bool manifestExists = dirExists && File.Exists(Path.Combine(root, "manifest.json"));
        bool indexExists = manifestExists && File.Exists(Path.Combine(root, "index.js"));
        string? customAppsRaw = null;
        if (indexExists)
        {
            var values = ReadConfigValues();
            values.TryGetValue("custom_apps", out customAppsRaw);
        }

        if (RustNativeCore.TrySpicetifyClassifyMarketplace(
                spicetifyInstalled, dirExists, manifestExists, indexExists, customAppsRaw, out int statusCode))
            return statusCode;

        if (!dirExists) return RustNativeCore.SpicetifyMarketplaceErrDirMissing;
        if (!manifestExists) return RustNativeCore.SpicetifyMarketplaceErrManifestMissing;
        if (!indexExists) return RustNativeCore.SpicetifyMarketplaceErrIndexMissing;
        if (string.IsNullOrWhiteSpace(customAppsRaw))
            return RustNativeCore.SpicetifyMarketplaceErrCustomAppsMissing;
        return customAppsRaw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains("marketplace", StringComparer.OrdinalIgnoreCase)
            ? RustNativeCore.SpicetifyMarketplaceReady
            : RustNativeCore.SpicetifyMarketplaceErrCustomAppsNoMarketplace;
    }

    private static bool IsMarketplaceReady(bool spicetifyInstalled) =>
        ClassifyMarketplaceStatus(spicetifyInstalled) == RustNativeCore.SpicetifyMarketplaceReady;

    private static string MarketplaceReadbackReason(bool spicetifyInstalled) =>
        ClassifyMarketplaceStatus(spicetifyInstalled) switch
        {
            RustNativeCore.SpicetifyMarketplaceReady => "OK",
            RustNativeCore.SpicetifyMarketplaceErrCliMissing => "Spicetify CLI nebylo po instalaci nalezeno.",
            RustNativeCore.SpicetifyMarketplaceErrDirMissing => "Chybí CustomApps\\marketplace.",
            RustNativeCore.SpicetifyMarketplaceErrManifestMissing => "Marketplace nemá manifest.json.",
            RustNativeCore.SpicetifyMarketplaceErrIndexMissing => "Marketplace nemá index.js.",
            RustNativeCore.SpicetifyMarketplaceErrCustomAppsMissing => "Spicetify config neobsahuje custom_apps.",
            _ => "Spicetify config custom_apps neobsahuje marketplace."
        };
    public static void InvalidateStatusCache()
    {
        lock (StatusCacheLock)
        {
            _statusGeneration++;
            _statusCache = null;
            _statusCacheAt = default;
            _statusInFlight = null;
        }
        InvalidateTweakStateCache();
    }

    public static async Task WarmAsync(CancellationToken token = default)
    {
        var statusTask = GetStatusAsync(token);
        var tweaksTask = GetTweakStateAsync(token);
        await Task.WhenAll(statusTask, tweaksTask).ConfigureAwait(false);
    }

    private static async Task ProbeVersionAsync(string exe)
    {
        try
        {
            var result = await UnelevatedProcessRunner.RunAsync(exe, "-v", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            if (result.Success && !string.IsNullOrWhiteSpace(result.StdOut))
            {
                _versionCache = result.StdOut.Trim();
                _versionCacheAt = DateTime.UtcNow;
                long stamp = 0;
                try { stamp = File.GetLastWriteTimeUtc(exe).Ticks; } catch { }
                UserScopedCacheService.Write("spicetify-version-v1", new SpicetifyVersionCachePayload(exe, stamp, _versionCache));
            }
        }
        catch (Exception ex) { LogService.Error("spicetify", "Background version probe failed", ex); }
        finally { Interlocked.Exchange(ref _versionProbeStarted, 0); }
    }

    private const string SpotifyInstallerUrl = "https://download.scdn.co/SpotifyFullSetupX64.exe";
    private static readonly HttpClient SpotifyHttp = new() { Timeout = TimeSpan.FromMinutes(6) };

    public static Task<ProcessResult> InstallSpotifyAsync(CancellationToken token, Action<string>? onOutput = null) => DownloadAndInstallSpotifyAsync(token, onOutput);
    public static Task<ProcessResult> UpdateSpotifyAsync(CancellationToken token, Action<string>? onOutput = null) => DownloadAndInstallSpotifyAsync(token, onOutput);


}
