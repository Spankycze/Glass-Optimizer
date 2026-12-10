using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsActions
{
    public static async Task RestoreDefenderAsync(CancellationToken token = default(CancellationToken))
    {
        var defenderTweaks = CatalogService.GetDefenderTweaks();
        await new TweakEngine().DetectAsync(defenderTweaks, token);
        foreach (var t in defenderTweaks) t.Pending = false;
        var errors = await new TweakEngine().ApplyAsync(defenderTweaks, token);
        if (errors.Count > 0) throw new InvalidOperationException("Defender restore nebyl plně ověřen: " + string.Join(" | ", errors));
        await SetExistingDefenderTasksAsync(enabled: true, token).ConfigureAwait(false);
    }

    private static async Task SetExistingDefenderTasksAsync(bool enabled, CancellationToken token)
    {
        string[] desiredPaths =
        {
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Cache Maintenance",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Cleanup",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Scheduled Scan",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Verification"
        };

        var scheduler = new TaskSchedulerService();
        IReadOnlyList<TaskInfo> inventory = await scheduler.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
        var existing = desiredPaths
            .Where(path => inventory.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            .Select(path => (Path: path, Enabled: enabled))
            .ToArray();

        if (existing.Length == 0)
        {
            LogService.Info("defender", "DEFENDER_TASKS_NOT_PRESENT");
            return;
        }

        string[] errors = await scheduler.SetEnabledBatchAsync(existing, token).ConfigureAwait(false);
        if (errors.Length > 0)
            throw new InvalidOperationException(
                "Defender scheduled task změna nebyla plně ověřena: " + string.Join(" | ", errors));

        IReadOnlyList<TaskInfo> verified = await scheduler.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
        string[] mismatched = existing
            .Where(change =>
            {
                TaskInfo? item = verified.FirstOrDefault(x => x.Path.Equals(change.Path, StringComparison.OrdinalIgnoreCase));
                return item == null || item.Enabled != change.Enabled;
            })
            .Select(change => change.Path)
            .ToArray();

        if (mismatched.Length > 0)
            throw new InvalidOperationException(
                $"Defender scheduled task read-back nesouhlasí pro: {string.Join(", ", mismatched)}");
    }

    public static bool IsTamperProtectionOn()
    {
        try
        {
            using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows Defender\\Features");
            int num = Convert.ToInt32(registryKey?.GetValue("TamperProtection", 0) ?? ((object)0));
            return (uint)(num - 4) <= 1u;
        }
        catch (Exception ex)
        {
            LogService.Error("defender", "Tamper Protection state read failed", ex);
            return false;
        }
    }

    public static async Task RestoreBalancedPowerPlanAsync(CancellationToken token = default(CancellationToken))
    {
        const string balancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";
        // A successful activation followed by a failed or canceled read-back must
        // not keep serving the pre-switch plan; the invalidation therefore runs in
        // a finally, not only on the verified path.
        try
        {
            await PowerPlanGuardService.DisableAsync(token);
            // `/setactive SCHEME_BALANCED` is PowerSetActiveScheme with that GUID and the
            // read-back is PowerGetActiveScheme, so the activation needs no process. A
            // refusal or an older native core keeps the verified tool pair.
            bool restored = RustNativeCore.TrySetActivePowerScheme(new Guid(balancedGuid)) &&
                RustNativeCore.TryGetActivePowerScheme(out Guid active) &&
                active.ToString("D").Equals(balancedGuid, StringComparison.OrdinalIgnoreCase);
            if (!restored)
            {
                var result = await PrivilegedProcessRunner.RunAsync(
                    "powercfg.exe", "/setactive SCHEME_BALANCED", TimeSpan.FromSeconds(10L), token).ConfigureAwait(false);
                if (!result.Success) throw new InvalidOperationException(result.StdErr + result.StdOut);

                var verify = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10L), token).ConfigureAwait(false);
                if (!verify.Success || !verify.StdOut.Contains(balancedGuid, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Balanced power plan read-back nepotvrdil aktivní výchozí plán. " + (verify.StdErr + verify.StdOut).Trim());
            }
        }
        finally
        {
            PowerPlanStateService.InvalidateCache();
        }
    }

    public static async Task<string> GetMemoryCompressionAsync(CancellationToken token = default)
    {
        lock (MemoryCompressionLock)
        {
            if (_memoryCompressionCache != null && DateTime.UtcNow - _memoryCompressionCacheAt < MemoryCompressionCacheTtl)
                return _memoryCompressionCache;
        }

        if (PersistentHardwareCacheService.TryReadMachineStable<MemoryCompressionPersistentState>(
                MemoryCompressionPersistentKey, MemoryCompressionCacheTtl, out var persisted) &&
            persisted != null)
        {
            string persistedText = "Memory Compression: " + persisted.Enabled;
            lock (MemoryCompressionLock)
            {
                _memoryCompressionCache = persistedText;
                _memoryCompressionCacheAt = DateTime.UtcNow;
            }
            LogService.Info("performance", $"MEMORY_COMPRESSION_PERSISTENT_HIT enabled={persisted.Enabled}");
            return persistedText;
        }

        Task<bool> work;
        lock (MemoryCompressionLock)
        {
            if (_memoryCompressionCache != null && DateTime.UtcNow - _memoryCompressionCacheAt < MemoryCompressionCacheTtl)
                return _memoryCompressionCache;

            if (_memoryCompressionInFlight == null)
            {
                var created = ReadMemoryCompressionSerializedAsync();
                _memoryCompressionInFlight = created;
                work = created;
                _ = ObserveMemoryCompressionAsync(created);
            }
            else
            {
                work = _memoryCompressionInFlight;
            }
        }

        bool enabled = await work.WaitAsync(token).ConfigureAwait(false);
        return "Memory Compression: " + enabled;
    }

    internal static async Task<string> GetMemoryCompressionForUiAsync(CancellationToken token = default)
    {
        lock (MemoryCompressionLock)
        {
            if (_memoryCompressionCache != null)
            {
                TimeSpan age = DateTime.UtcNow - _memoryCompressionCacheAt;
                if (age < MemoryCompressionCacheTtl)
                    return _memoryCompressionCache;
                if (age < MemoryCompressionUiStaleTtl)
                {
                    QueueMemoryCompressionRefreshLocked();
                    LogService.Info("performance", $"MEMORY_COMPRESSION_UI_STALE_MEMORY_HIT ageMs={age.TotalMilliseconds:0}");
                    return _memoryCompressionCache;
                }
            }
        }

        if (PersistentHardwareCacheService.TryReadMachineStable<MemoryCompressionPersistentState>(
                MemoryCompressionPersistentKey, MemoryCompressionUiStaleTtl, out var persisted, out var persistedAge) &&
            persisted != null)
        {
            string text = "Memory Compression: " + persisted.Enabled;
            lock (MemoryCompressionLock)
            {
                _memoryCompressionCache = text;
                _memoryCompressionCacheAt = DateTime.UtcNow - persistedAge;
                if (persistedAge >= MemoryCompressionCacheTtl)
                    QueueMemoryCompressionRefreshLocked();
            }
            LogService.Info("performance", $"MEMORY_COMPRESSION_UI_PERSISTENT_HIT ageMs={persistedAge.TotalMilliseconds:0}");
            return text;
        }

        return await GetMemoryCompressionAsync(token).ConfigureAwait(false);
    }

    private static void QueueMemoryCompressionRefreshLocked()
    {
        if (_memoryCompressionInFlight is { IsCompleted: false }) return;
        var created = Task.Run(async () =>
        {
            await Task.Yield();
            return await ReadMemoryCompressionSerializedAsync().ConfigureAwait(false);
        });
        _memoryCompressionInFlight = created;
        _ = ObserveMemoryCompressionAsync(created);
    }


    private const string UsbPowerSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string UsbSelectiveSuspendSetting = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";


}
