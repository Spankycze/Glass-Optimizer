using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record WindowsUpdateCenterStatus(bool RebootPending, bool Paused, DateTime? PauseUntil, string Services, int RecentErrorCount, string LastError);
public sealed record AvailableDriverUpdate(string Title, string DriverClass, string Provider, string Version);
public sealed record AppHealthCheck(string Name, bool Ok, string Detail);
public sealed record StorageAdvancedStatus(string Volumes, string Physical);

public static partial class AdvancedCenterService
{
    private static WindowsUpdateCenterStatus? _windowsUpdateCache;
    private static DateTime _windowsUpdateCacheAt;
    private static readonly object WindowsUpdateGate = new();
    private static Task<WindowsUpdateCenterStatus>? _windowsUpdateInFlight;
    private static int _windowsUpdateGeneration;
    private static IReadOnlyList<AppHealthCheck>? _appHealthCache;
    private static DateTime _appHealthCacheAt;
    private static readonly object WingetHealthGate = new();
    private static AppHealthCheck? _wingetHealthCache;
    private static DateTime _wingetHealthCacheAt;
    private static Task<AppHealthCheck>? _wingetHealthInFlight;
    private static StorageAdvancedStatus? _storageCache;
    private static DateTime _storageCacheAt;
    private static readonly object StorageGate = new();
    private static Task<StorageAdvancedStatus>? _storageInFlight;
    private static readonly string[] WindowsUpdatePauseValueNames =
    {
        "PauseUpdatesStartTime", "PauseUpdatesExpiryTime",
        "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
        "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime"
    };


    public static async Task SetWindowsUpdatePauseAsync(bool pause, CancellationToken token = default)
    {
        if (await SetWindowsUpdatePauseWorkerPhaseAsync(pause, token)) return;
        await SetWindowsUpdatePauseRegistryPhaseAsync(pause, token);
    }


}
