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

public enum DebloatRisk { Safe, Optional, Advanced, Protected }
public enum DebloatCategory { MicrosoftExtras, Media, Gaming, Communication, Tools, ThirdParty, System }

public sealed record InstalledAppInfo(string PackageName, string PackageFullName, string FamilyName,
    string DisplayName, string Publisher, string? LogoPath, bool Recommended, DebloatCategory Category,
    DebloatRisk Risk, bool Protected, string Reason)
{
    public string RiskLabel => Risk switch { DebloatRisk.Safe => "Safe", DebloatRisk.Optional => "Optional", DebloatRisk.Advanced => "Advanced", _ => "Protected" };
    public string CategoryLabel => Category switch
    {
        DebloatCategory.MicrosoftExtras => "Microsoft Extras",
        DebloatCategory.Media => "Média",
        DebloatCategory.Gaming => "Gaming",
        DebloatCategory.Communication => "Komunikace",
        DebloatCategory.Tools => "Nástroje",
        DebloatCategory.ThirdParty => "Third-party",
        _ => "Systém"
    };
}

public static class InstalledAppService
{
    private static readonly object CacheLock = new();
    private const string PersistentSummaryKey = "installed-apps-summary-v2";
    private const string PersistentLogoMapKey = "installed-app-logo-map-v1";
    private const string AppModelRepositoryPackages =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    private static readonly TimeSpan PersistentSummaryTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DisplaySummaryTtl = TimeSpan.FromHours(2);
    private static readonly TimeSpan PersistentLogoMapTtl = TimeSpan.FromDays(7);
    private static InstalledAppInfo[]? _summaryCache;
    private static IReadOnlyList<InstalledAppInfo>? _detailCache;
    private static DateTime _summaryCacheAt;
    private static DateTime _detailCacheAt;
    private static Task<IReadOnlyList<InstalledAppInfo>>? _summaryFlight;
    private static Task<IReadOnlyList<InstalledAppInfo>>? _detailFlight;
    private static int _inventoryGeneration;
    private static int _summaryJoinDetailCount;
    private static bool _summaryNeedsBackgroundRefresh;
    internal static int SummaryJoinDetailCountForSmoke => Volatile.Read(ref _summaryJoinDetailCount);
    private static readonly FrozenSet<string> RecommendedNames = new[]
    {
        "Clipchamp.Clipchamp", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp",
        "Microsoft.Getstarted", "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.People", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps", "Microsoft.PowerAutomateDesktop",
        "Microsoft.ZuneVideo", "MSTeams", "Microsoft.Windows.DevHome"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly BoundedLruCache<string, string?> LogoPathCache = new(128, StringComparer.OrdinalIgnoreCase);
    private static readonly object PersistentLogoMapLock = new();
    private static Dictionary<string, string?>? _persistentLogoMapMemory;

    private static readonly string[] ProtectedNames =
    {
        "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI",
        "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl", "Microsoft.LockApp",
        "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.Search", "Microsoft.WindowsAppRuntime",
        "MicrosoftWindows.Client.CBS", "MicrosoftWindows.Client.Core", "MicrosoftWindows.Client.FileExp",
        "Microsoft.Win32WebViewHost", "Microsoft.WindowsAppRuntime.CBS"
    };
    private static readonly string[] ProtectedNamePrefixes =
        Array.ConvertAll(ProtectedNames, name => name + ".");

    // Shared protection rule for the catalog, user request and privileged
    // worker. Cached UI metadata must never be the sole protection boundary.
    internal static bool IsProtectedPackageName(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName)) return false;
        for (int i = 0; i < ProtectedNames.Length; i++)
        {
            if (packageName.Equals(ProtectedNames[i], StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith(ProtectedNamePrefixes[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static IReadOnlyList<InstalledAppInfo>? TryGetMemorySnapshot(bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            return cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5) ? cache : null;
        }
    }

    public static Task<bool> TryWarmDisplaySnapshotAsync(CancellationToken token = default) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return TryGetDisplaySnapshot() != null;
        }, token);

    public static IReadOnlyList<InstalledAppInfo>? TryGetDisplaySnapshot()
    {
        var memory = TryGetMemorySnapshot(includeLogos: false);
        if (memory != null) return memory;

        // The UI uses TryGetMemorySnapshot for first paint. Merely returning
        // the disk snapshot left that UI snapshot null, producing another
        // loading hero and a redundant page build after every cold hydration.
        int generation;
        lock (CacheLock) generation = _inventoryGeneration;
        if (!UserScopedCacheService.TryRead<InstalledAppInfo[]>(
                PersistentSummaryKey, DisplaySummaryTtl, out var persisted, out var age) ||
            persisted is not { Length: > 0 })
            return null;

        bool stale = age > PersistentSummaryTtl;
        lock (CacheLock)
        {
            // A refresh/explicit uninstall may have invalidated cache while
            // the disk read was running. Never resurrect an obsolete snapshot.
            if (generation != _inventoryGeneration) return null;
            if (_summaryCache != null &&
                DateTime.UtcNow - _summaryCacheAt < TimeSpan.FromMinutes(5))
                return _summaryCache;
            _summaryCache = persisted;
            _summaryCacheAt = DateTime.UtcNow;
            _summaryNeedsBackgroundRefresh = stale;
        }
        LogService.Info("debloat", stale
            ? $"DEBLOAT_STALE_DISPLAY_HIT count={persisted.Length} ageSec={age.TotalSeconds:0} hydrated=true"
            : $"DEBLOAT_PERSISTENT_DISPLAY_HIT count={persisted.Length} ageSec={age.TotalSeconds:0} hydrated=true");
        return persisted;
    }

    public static IReadOnlyList<InstalledAppInfo>? TryGetFreshSnapshot(bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return cache;
        }

        if (includeLogos)
        {
            var summary = TryGetFreshSnapshot(includeLogos: false);
            if (summary == null ||
                !UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                    PersistentLogoMapKey, PersistentLogoMapTtl, out var persistedLogos) ||
                persistedLogos == null ||
                persistedLogos.Count == 0)
                return null;

            int covered = 0;
            int resolved = 0;
            var detailed = summary.Select(app =>
            {
                if (!persistedLogos.TryGetValue(app.PackageFullName, out var logo))
                    return app;

                covered++;
                if (logo != null && !File.Exists(logo))
                    return app;

                if (!string.IsNullOrWhiteSpace(logo)) resolved++;
                LogoPathCache.Set(app.PackageFullName, logo);
                return app with { LogoPath = logo };
            }).ToArray();

            if (covered == 0) return null;

            lock (CacheLock)
            {
                _detailCache = detailed;
                _detailCacheAt = DateTime.UtcNow;
            }
            LogService.Info("debloat",
                $"Persistent installed-app detail cache hydrated count={detailed.Length} coverage={covered} logos={resolved}");
            return detailed;
        }

        if (!UserScopedCacheService.TryRead<InstalledAppInfo[]>(PersistentSummaryKey, PersistentSummaryTtl, out var persisted) ||
            persisted is not { Length: > 0 })
            return null;

        lock (CacheLock)
        {
            if (_summaryCache == null || DateTime.UtcNow - _summaryCacheAt >= TimeSpan.FromMinutes(5))
            {
                _summaryCache = persisted;
                _summaryCacheAt = DateTime.UtcNow;
                _summaryNeedsBackgroundRefresh = false;
                LogService.Info("debloat", $"Persistent installed-app summary cache hydrated count={persisted.Length} refreshPending=false");
            }
            return _summaryCache;
        }
    }

    public static Task<IReadOnlyList<InstalledAppInfo>> GetInstalledAsync(CancellationToken token = default, bool forceRefresh = false, bool includeLogos = false)
    {
        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (!forceRefresh && cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return Task.FromResult(cache);
            if (!forceRefresh && !includeLogos && _detailFlight != null && !_detailFlight.IsCompleted)
            {
                Interlocked.Increment(ref _summaryJoinDetailCount);
                LogService.Info("debloat", "INSTALLED_APP_SUMMARY_JOIN_DETAIL source=initial-cache-check");
                return AwaitDetailFlightAsSummaryAsync(_detailFlight, token);
            }

            var flight = includeLogos ? _detailFlight : _summaryFlight;
            if (flight != null && !flight.IsCompleted)
                return flight.WaitAsync(token);
        }

        if (!forceRefresh && !includeLogos &&
            UserScopedCacheService.TryRead<InstalledAppInfo[]>(PersistentSummaryKey, PersistentSummaryTtl, out var persisted) &&
            persisted is { Length: > 0 })
        {
            lock (CacheLock)
            {
                if (_summaryCache == null || DateTime.UtcNow - _summaryCacheAt >= TimeSpan.FromMinutes(5))
                {
                    _summaryCache = persisted;
                    _summaryCacheAt = DateTime.UtcNow;
                    _summaryNeedsBackgroundRefresh = false;
                }
                LogService.Info("debloat", $"Persistent installed-app summary cache hit count={_summaryCache.Length} refreshPending={_summaryNeedsBackgroundRefresh}");
                return Task.FromResult<IReadOnlyList<InstalledAppInfo>>(_summaryCache);
            }
        }

        lock (CacheLock)
        {
            var cache = includeLogos ? _detailCache : _summaryCache;
            var cacheAt = includeLogos ? _detailCacheAt : _summaryCacheAt;
            if (!forceRefresh && cache != null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(5))
                return Task.FromResult(cache);
            if (!forceRefresh && !includeLogos && _detailFlight != null && !_detailFlight.IsCompleted)
            {
                Interlocked.Increment(ref _summaryJoinDetailCount);
                LogService.Info("debloat", "INSTALLED_APP_SUMMARY_JOIN_DETAIL source=create-flight-check");
                return AwaitDetailFlightAsSummaryAsync(_detailFlight, token);
            }
            var flight = includeLogos ? _detailFlight : _summaryFlight;
            if (flight != null && !flight.IsCompleted)
                return flight.WaitAsync(token);

            if (forceRefresh) _inventoryGeneration++;
            int generation = _inventoryGeneration;
            // The detail scan stays in this process: a worker inherits our token, so a
            // child would add a process launch without adding any privilege.
            var created = !includeLogos
                ? Task.Run(() => Scan(CancellationToken.None, includeLogos, generation))
                : RefreshDetailFromFreshSummaryAsync(generation, CancellationToken.None);
            if (includeLogos) _detailFlight = created; else _summaryFlight = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                lock (CacheLock)
                {
                    if (includeLogos)
                    {
                        if (ReferenceEquals(_detailFlight, created)) _detailFlight = null;
                    }
                    else if (ReferenceEquals(_summaryFlight, created))
                    {
                        _summaryFlight = null;
                    }
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return created.WaitAsync(token);
        }
    }

    private static async Task<IReadOnlyList<InstalledAppInfo>> RefreshDetailFromFreshSummaryAsync(
        int generation,
        CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var summary = await Task.Run(
            () => Scan(token, includeLogos: false, generation),
            token).ConfigureAwait(false);
        long summaryMs = sw.ElapsedMilliseconds;

        if (!UserScopedCacheService.TryRead<Dictionary<string, string?>>(
                PersistentLogoMapKey, PersistentLogoMapTtl, out var persistedLogos) ||
            persistedLogos == null || persistedLogos.Count == 0)
        {
            LogService.Info("debloat", $"DEBLOAT_DETAIL_FAST_FALLBACK reason=no-logo-map summaryMs={summaryMs}");
            return await Task.Run(() => Scan(token, includeLogos: true, generation), token).ConfigureAwait(false);
        }

        var detailed = new InstalledAppInfo[summary.Count];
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

    private static async Task<IReadOnlyList<InstalledAppInfo>> AwaitDetailFlightAsSummaryAsync(
        Task<IReadOnlyList<InstalledAppInfo>> detailFlight,
        CancellationToken token)
    {
        await detailFlight.WaitAsync(token).ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_summaryCache != null && DateTime.UtcNow - _summaryCacheAt < TimeSpan.FromMinutes(5))
                return _summaryCache;
        }

        var detail = await detailFlight.ConfigureAwait(false);
        return detail.Select(x => string.IsNullOrWhiteSpace(x.LogoPath) ? x : x with { LogoPath = null }).ToArray();
    }

    private static void PublishCache(IReadOnlyList<InstalledAppInfo> result, bool includeLogos, int generation)
    {
        InstalledAppInfo[] summary = includeLogos
            ? result.Select(x => string.IsNullOrWhiteSpace(x.LogoPath) ? x : x with { LogoPath = null }).ToArray()
            : result as InstalledAppInfo[] ?? result.ToArray();
        DateTime now = DateTime.UtcNow;
        lock (CacheLock)
        {
            if (generation != _inventoryGeneration) return;
            _summaryCache = summary;
            _summaryCacheAt = now;
            _summaryNeedsBackgroundRefresh = false;
            if (includeLogos)
            {
                _detailCache = result;
                _detailCacheAt = now;
            }
            // The durable copy has to follow the same generation check as the
            // in-memory one. Written after the lock, an old inventory flight
            // could land last and leave the next start reading stale apps.
            UserScopedCacheService.Write(PersistentSummaryKey, summary);
        }
    }

    public static bool SummaryNeedsBackgroundRefresh
    {
        get { lock (CacheLock) return _summaryNeedsBackgroundRefresh; }
    }

    public static void TrimHeavyCache()
    {
        lock (CacheLock)
        {
            _inventoryGeneration++;
            _detailCache = null; _detailCacheAt = default;
            _detailFlight = null;
            LogoPathCache.Clear();
        }
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _inventoryGeneration++;
            _summaryCache = null; _detailCache = null;
            _summaryCacheAt = default; _detailCacheAt = default;
            _summaryFlight = null; _detailFlight = null;
            _summaryNeedsBackgroundRefresh = false;
            LogoPathCache.Clear();
        }
        UserScopedCacheService.Remove(PersistentSummaryKey);
    }
    private static IReadOnlyList<InstalledAppInfo> Scan(CancellationToken token, bool includeLogos, int generation)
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
    private const int MetadataReaders = 6;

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
    internal static RustNativeCore.InstalledPackageRow? FindRegisteredPackage(
        string packageFullName, bool allUsers, bool includeDetails = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(packageFullName);
        if (RustNativeCore.TryFindInstalledPackage(
                packageFullName, allUsers, includeDetails, out var nativePackage))
            return nativePackage;

        var pm = new PackageManager();
        try
        {
            Package? package = allUsers
                ? pm.FindPackage(packageFullName)
                : pm.FindPackageForUser(string.Empty, packageFullName);
            if (package is null) return null;
            string name = package.Id.Name;
            bool framework = package.IsFramework;
            bool resource = !framework && package.IsResourcePackage;
            string? root = includeDetails ? TryInstalledRoot(package, packageFullName) : null;
            string? logo = includeDetails ? TryPackageLogoRelativePath(package) : null;
            return new RustNativeCore.InstalledPackageRow(name, framework, resource, root, logo);
        }
        catch (ArgumentException)
        {
            // The deployment API rejects a malformed identity instead of
            // returning no match, which is the verdict the caller expects.
            return null;
        }
    }

    internal static bool IsPackageRegistered(string packageFullName, bool allUsers)
    {
        // All-users removal requires all-users read-back at both worker and
        // caller boundaries. A failed query is not proof of removal.
        if (string.IsNullOrWhiteSpace(packageFullName))
            throw new ArgumentException("Identita balíčku nesmí být prázdná.", nameof(packageFullName));
        return FindRegisteredPackage(packageFullName, allUsers) != null;
    }

    // A journal row carries the package identity only, and an uninstalled
    // package is by definition absent from the inventory, so the undo path
    // rebuilds the fields the removal guard reads. The verdicts are the same
    // expressions the inventory uses; only the display name comes from the log.
    internal static InstalledAppInfo RestoreTarget(string packageFullName, string? displayName)
    {
        int separator = packageFullName.IndexOf('_');
        string name = separator > 0 ? packageFullName[..separator] : packageFullName;
        bool protectedApp = IsProtectedPackageName(name);
        bool recommended = !protectedApp && RecommendedNames.Contains(name);
        DebloatRisk risk = protectedApp ? DebloatRisk.Protected
            : recommended ? DebloatRisk.Safe
            : IsMicrosoftPackageName(name) ? DebloatRisk.Advanced
            : DebloatRisk.Optional;
        return new InstalledAppInfo(name, packageFullName, string.Empty,
            string.IsNullOrWhiteSpace(displayName) ? name : displayName!,
            string.Empty, null, recommended, Classify(name, protectedApp), risk, protectedApp,
            "Záznam o odebrání v Centrum obnovy.");
    }

    public static Task<bool> IsPackageInstalledAsync(
        string packageFullName, CancellationToken token = default, bool allUsers = false)
    {
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return IsPackageRegistered(packageFullName, allUsers);
        }, token);
    }

    internal static void ClearMemoryCacheForSmoke()
    {
        lock (CacheLock)
        {
            _summaryCache = null;
            _detailCache = null;
            _summaryCacheAt = default;
            _detailCacheAt = default;
            _summaryFlight = null;
            _detailFlight = null;
            _summaryNeedsBackgroundRefresh = false;
            LogoPathCache.Clear();
        }
        lock (PersistentLogoMapLock) _persistentLogoMapMemory = null;
    }

    internal static void ClearPersistentLogoCacheForSmoke()
    {
        lock (PersistentLogoMapLock) _persistentLogoMapMemory = null;
        UserScopedCacheService.Remove(PersistentLogoMapKey);
    }

    public static (int Summary, int Detail, int Logos) CacheStats()
    {
        lock (CacheLock) return (_summaryCache?.Length ?? 0, _detailCache?.Count ?? 0, LogoPathCache.Count);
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
