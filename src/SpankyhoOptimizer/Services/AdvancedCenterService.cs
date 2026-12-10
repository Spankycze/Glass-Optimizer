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
        if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
        {
            // A lost worker answer does not recall the dispatched pause change,
            // so the caches must not keep vouching for the pre-dispatch state.
            bool dispatched = false;
            try
            {
                dispatched = true;
                await WorkerClientService.RunAsync<WorkerAck>(
                    "windows-update-pause",
                    WorkerPayloads.Encode(new BooleanMutationRequest(pause)),
                    TimeSpan.FromSeconds(45),
                    token).ConfigureAwait(false);
                InvalidateWindowsUpdateCaches();
                WindowsUpdateCenterStatus clientVerified = NativeSystemProbeService.ReadWindowsUpdateStatus();
                if (clientVerified.Paused != pause)
                    throw new InvalidOperationException(
                        $"Windows Update pause read-back po workeru nesouhlasí. Požadováno={pause}, skutečnost={clientVerified.Paused}.");
                return;
            }
            catch { if (dispatched) InvalidateWindowsUpdateCaches(); throw; }
        }

        const string settingsPath = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(settingsPath, writable: true);
        if (key == null) throw new InvalidOperationException("Windows Update settings registry není dostupný.");

        // The capture asks one question per name - is it there, of what type, with
        // what data - and each managed answer enumerates every value name of the
        // key before looking this one up twice more. A native point read answers
        // all three in a single query. The writable handle stays the authority for
        // the write itself and for the read-back that follows it.
        var original = WindowsUpdatePauseValueNames.ToDictionary(
            name => name,
            name =>
            {
                RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                    Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64,
                    settingsPath, name);
                if (reading is { } answer)
                    return (
                        Exists: answer.Present,
                        Value: answer.Present ? answer.Value : null,
                        Kind: answer.Present
                            ? (Microsoft.Win32.RegistryValueKind)answer.Kind
                            : Microsoft.Win32.RegistryValueKind.String);
                bool exists = key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase);
                object? value = exists
                    ? key.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames)
                    : null;
                Microsoft.Win32.RegistryValueKind kind = exists
                    ? key.GetValueKind(name)
                    : Microsoft.Win32.RegistryValueKind.String;
                return (Exists: exists, Value: value, Kind: kind);
            },
            StringComparer.OrdinalIgnoreCase);

        try
        {
            if (pause)
            {
                var now = DateTime.UtcNow;
                var end = now.AddDays(7);
                key.SetValue("PauseUpdatesStartTime", now.ToString("o"));
                key.SetValue("PauseUpdatesExpiryTime", end.ToString("o"));
                key.SetValue("PauseFeatureUpdatesStartTime", now.ToString("o"));
                key.SetValue("PauseFeatureUpdatesEndTime", end.ToString("o"));
                key.SetValue("PauseQualityUpdatesStartTime", now.ToString("o"));
                key.SetValue("PauseQualityUpdatesEndTime", end.ToString("o"));
            }
            else
            {
                foreach (string name in WindowsUpdatePauseValueNames)
                    key.DeleteValue(name, throwOnMissingValue: false);
                await PrivilegedProcessRunner.RunAsync(
                    "UsoClient.exe", "StartScan", TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }

            InvalidateWindowsUpdateCaches();
            WindowsUpdateCenterStatus verified = NativeSystemProbeService.ReadWindowsUpdateStatus();
            if (verified.Paused != pause)
                throw new InvalidOperationException(
                    $"Windows Update pause read-back nesouhlasí. Požadováno={pause}, skutečnost={verified.Paused}.");
        }
        catch
        {
            foreach (string name in WindowsUpdatePauseValueNames)
            {
                var snapshot = original[name];
                if (snapshot.Exists)
                    key.SetValue(name, snapshot.Value!, snapshot.Kind);
                else
                    key.DeleteValue(name, throwOnMissingValue: false);
            }

            foreach (string name in WindowsUpdatePauseValueNames)
            {
                var snapshot = original[name];
                bool exists = key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase);
                if (exists != snapshot.Exists)
                    throw new InvalidOperationException(
                        $"Windows Update pause rollback nepotvrdil existenci hodnoty {name}.");
                if (!snapshot.Exists) continue;

                object? actual = key.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
                Microsoft.Win32.RegistryValueKind actualKind = key.GetValueKind(name);
                if (actualKind != snapshot.Kind || !RegistryValueEquals(actual, snapshot.Value))
                    throw new InvalidOperationException(
                        $"Windows Update pause rollback nepotvrdil původní hodnotu {name}.");
            }

            InvalidateWindowsUpdateCaches();
            throw;
        }
    }


}
