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

    private static async Task ObserveMemoryCompressionAsync(Task<bool> created)
    {
        try
        {
            bool result = await created.ConfigureAwait(false);
            PersistentHardwareCacheService.WriteMachineStable(
                MemoryCompressionPersistentKey,
                new MemoryCompressionPersistentState(result));
            lock (MemoryCompressionLock)
            {
                _memoryCompressionCache = "Memory Compression: " + result;
                _memoryCompressionCacheAt = DateTime.UtcNow;
                if (ReferenceEquals(_memoryCompressionInFlight, created))
                    _memoryCompressionInFlight = null;
            }
        }
        catch
        {
            lock (MemoryCompressionLock)
                if (ReferenceEquals(_memoryCompressionInFlight, created))
                    _memoryCompressionInFlight = null;
        }
    }

    internal static async Task RunMemoryCompressionCacheSmokeAsync(CancellationToken token)
    {
        // Never delete or rewrite the real machine-stable memory-compression
        // entry that the installed app and RuntimeHosts share. The envelope
        // contract (value/fingerprint/age/cleanup) is proven on a temp root.
        await Task.Yield();
        PersistentHardwareCacheService.RunIsolatedPersistenceSmoke();

        // Read-only state projection: the persistent state type and its Czech/
        // English text mapping must stay stable without any native write.
        if (!MemoryCompressionCacheText(true).StartsWith("Memory Compression: ", StringComparison.Ordinal) ||
            !MemoryCompressionCacheText(false).StartsWith("Memory Compression: ", StringComparison.Ordinal) ||
            string.Equals(MemoryCompressionCacheText(true), MemoryCompressionCacheText(false), StringComparison.Ordinal))
            throw new InvalidOperationException("Memory Compression state text projection regressed.");

        LogService.Info("MEMORY_COMPRESSION_CACHE_SMOKE_OK isolatedCache=true " +
            "actualUserCacheTouched=false nativeWrite=false");
    }

    private static string MemoryCompressionCacheText(bool enabled) => "Memory Compression: " + enabled;

    private static async Task<bool> ReadMemoryCompressionSerializedAsync()
    {
        await MemoryCompressionProviderGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => GetMemoryCompressionNative(CancellationToken.None)).ConfigureAwait(false);
        }
        finally
        {
            MemoryCompressionProviderGate.Release();
        }
    }

    public static async Task SetMemoryCompressionAsync(bool enabled, CancellationToken token = default)
    {
        await MemoryCompressionProviderGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            try
            {
                await Task.Run(() => SetMemoryCompressionNative(enabled, token), token).ConfigureAwait(false);
                PersistentHardwareCacheService.WriteMachineStable(
                    MemoryCompressionPersistentKey,
                    new MemoryCompressionPersistentState(enabled));
                lock (MemoryCompressionLock)
                {
                    _memoryCompressionCache = "Memory Compression: " + enabled;
                    _memoryCompressionCacheAt = DateTime.UtcNow;
                }
            }
            catch
            {
                // A native write can fail halfway, leaving the machine state unknown;
                // the stale display string must not survive it.
                lock (MemoryCompressionLock)
                {
                    _memoryCompressionCache = null;
                }
                throw;
            }
            finally
            {
                MemoryStateService.Invalidate();
            }
        }
        finally
        {
            MemoryCompressionProviderGate.Release();
        }
    }

    private static ManagementScope GetMemoryCompressionScope()
    {
        if (_memoryCompressionScope is { IsConnected: true })
            return _memoryCompressionScope;

        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\PS_MMAgent");
        scope.Connect();
        _memoryCompressionScope = scope;
        return scope;
    }

    private static bool GetMemoryCompressionNative(CancellationToken token)
    {
        if (!WindowsCapabilityService.Supports("ps_mmagent")) throw new PlatformNotSupportedException("Memory Compression provider PS_MMAgent není na tomto Windows buildu dostupný.");
        token.ThrowIfCancellationRequested();
        return RustNativeCore.TryGetMemoryCompressionState()
            ?? throw new InvalidOperationException("MMAgent nevrátil stav Memory Compression.");
    }

    private static void SetMemoryCompressionNative(bool enabled, CancellationToken token)
    {
        if (!WindowsCapabilityService.Supports("ps_mmagent")) throw new PlatformNotSupportedException("Memory Compression provider PS_MMAgent není na tomto Windows buildu dostupný.");
        token.ThrowIfCancellationRequested();
        try
        {
            var scope = GetMemoryCompressionScope();
            using var cls = new ManagementClass(scope, new ManagementPath("PS_MMAgent"), null);
            string method = enabled ? "Enable" : "Disable";
            using var input = cls.GetMethodParameters(method);
            input["MemoryCompression"] = true;
            using var output = cls.InvokeMethod(method, input, null);
            if (output != null && output["ReturnValue"] != null && Convert.ToUInt32(output["ReturnValue"]) != 0)
                throw new InvalidOperationException($"MMAgent {method} selhal: {output["ReturnValue"]}");
        }
        catch (ManagementException)
        {
            _memoryCompressionScope = null;
            throw;
        }
        if (GetMemoryCompressionNative(token) != enabled)
            throw new InvalidOperationException("Memory Compression read-back nepotvrdil požadovaný stav.");
    }

    private const string UsbPowerSubgroup = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string UsbSelectiveSuspendSetting = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    /// <summary>
    /// Resolves the AC index of a setting in the active scheme through the native power
    /// API, which returns the same number <c>powercfg</c> prints as "Current AC Power
    /// Setting Index" without launching a process. A scheme list without exactly one
    /// active entry gives no answer, so the caller keeps reading the tool.
    /// </summary>
    private static bool TryReadActiveAcValueNative(string subgroup, string setting, out uint acValue)
    {
        acValue = 0;
        if (!RustNativeCore.IsAvailable ||
            !Guid.TryParse(subgroup, out Guid subgroupGuid) ||
            !Guid.TryParse(setting, out Guid settingGuid))
            return false;
        var schemes = RustNativeCore.TryGetPowerSchemeSnapshot();
        if (schemes is null) return false;
        var active = schemes.Where(x => x.Active).ToArray();
        return active.Length == 1 &&
            RustNativeCore.TryReadAcPowerValueIndex(active[0].Guid, subgroupGuid, settingGuid, out acValue);
    }

    public static async Task<bool?> GetUsbSelectiveSuspendDisabledAsync(CancellationToken token = default)
    {
        if (TryReadActiveAcValueNative(UsbPowerSubgroup, UsbSelectiveSuspendSetting, out uint nativeAcValue))
            return nativeAcValue == 0;

        var query = await ProcessRunner.RunAsync(
            "powercfg.exe",
            $"/query SCHEME_CURRENT {UsbPowerSubgroup} {UsbSelectiveSuspendSetting}",
            TimeSpan.FromSeconds(15),
            token).ConfigureAwait(false);
        if (!query.Success) return null;

        Match ac = CurrentAcPowerSettingIndexRegex().Match(query.StdOut ?? string.Empty);
        if (!ac.Success) return null;

        uint actual = Convert.ToUInt32(ac.Groups["hex"].Value[2..], 16);
        return actual == 0;
    }

    public static async Task SetUsbSelectiveSuspendAsync(bool disabled, CancellationToken token = default)
    {
        var value = disabled ? 0 : 1;
        // The write is effective before the verification reads run; a failed or
        // canceled read-back must not leave the plan cache serving the old value.
        try
        {
            if (!TryWriteCurrentAcValueNative(UsbPowerSubgroup, UsbSelectiveSuspendSetting, value))
            {
                var r = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/setacvalueindex SCHEME_CURRENT {UsbPowerSubgroup} {UsbSelectiveSuspendSetting} {value}", TimeSpan.FromSeconds(15), token);
                if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut);
            }
            if (!TryReapplyActiveSchemeNative())
            {
                var active = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/setactive SCHEME_CURRENT", TimeSpan.FromSeconds(15), token);
                if (!active.Success) throw new InvalidOperationException(active.StdErr + active.StdOut);
            }
            await VerifyCurrentPowerOptionAsync(UsbPowerSubgroup, UsbSelectiveSuspendSetting, value, token);
        }
        finally
        {
            PowerPlanStateService.InvalidateCache();
        }
    }

    public static async Task SetCurrentPowerOptionAsync(string subgroup, string setting, int value, CancellationToken token = default)
    {
        // Symmetric with SetUsbSelectiveSuspendAsync: invalidate whatever the
        // verification outcome was, because the AC value was already written.
        try
        {
            if (!TryWriteCurrentAcValueNative(subgroup, setting, value))
            {
                var r = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/setacvalueindex SCHEME_CURRENT {subgroup} {setting} {value}", TimeSpan.FromSeconds(15), token);
                if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut);
            }
            if (!TryReapplyActiveSchemeNative())
            {
                var active = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/setactive SCHEME_CURRENT", TimeSpan.FromSeconds(15), token);
                if (!active.Success) throw new InvalidOperationException(active.StdErr + active.StdOut);
            }
            await VerifyCurrentPowerOptionAsync(subgroup, setting, value, token);
        }
        finally
        {
            PowerPlanStateService.InvalidateCache();
        }
    }

    /// Writes one AC value of the active scheme through `PowerWriteACValueIndex`,
    /// the call behind `powercfg /setacvalueindex SCHEME_CURRENT`. A token that is
    /// not a GUID, an older native core and a refused write all answer false, so
    /// the privileged tool path still runs and the read-back below stays valid.
    private static bool TryWriteCurrentAcValueNative(string subgroup, string setting, int value)
    {
        if (value < 0) return false;
        if (!Guid.TryParse(subgroup, out Guid subgroupGuid) ||
            !Guid.TryParse(setting, out Guid settingGuid))
            return false;
        return RustNativeCore.TryWriteActiveSchemeAcValueIndex(
            subgroupGuid, settingGuid, (uint)value, out int code) && code == 0;
    }

    /// `powercfg /setactive SCHEME_CURRENT` re-applies the scheme Windows already
    /// considers active, which is the same `PowerSetActiveScheme` with its own GUID.
    private static bool TryReapplyActiveSchemeNative() =>
        RustNativeCore.TryGetActivePowerScheme(out Guid active) &&
        RustNativeCore.TrySetActivePowerScheme(active);

    private static async Task VerifyCurrentPowerOptionAsync(string subgroup, string setting, int expectedValue, CancellationToken token)
    {
        if (TryReadActiveAcValueNative(subgroup, setting, out uint nativeAcValue))
        {
            if (nativeAcValue != (uint)expectedValue)
                throw new InvalidOperationException(
                    $"Read-back {setting} nepotvrdil AC hodnotu {expectedValue}; aktuálně {nativeAcValue}.");
            return;
        }

        var query = await ProcessRunner.RunAsync("powercfg.exe", $"/query SCHEME_CURRENT {subgroup} {setting}", TimeSpan.FromSeconds(15), token);
        if (!query.Success) throw new InvalidOperationException("Nelze ověřit power setting: " + query.StdErr + query.StdOut);
        Match ac = CurrentAcPowerSettingIndexRegex().Match(query.StdOut ?? string.Empty);
        if (!ac.Success)
            throw new InvalidOperationException($"Read-back {setting} nevrátil AC index.");

        uint actual = Convert.ToUInt32(ac.Groups["hex"].Value[2..], 16);
        if (actual != (uint)expectedValue)
            throw new InvalidOperationException($"Read-back {setting} nepotvrdil AC hodnotu {expectedValue}; aktuálně {actual}.");
    }

    [GeneratedRegex(@"Current AC Power Setting Index:\s*(?<hex>0x[0-9a-fA-F]+)", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex CurrentAcPowerSettingIndexRegex();

    public static async Task FlushDnsAsync(CancellationToken token = default)
    {
        // DnsFlushResolverCache is the whole of what `ipconfig /flushdns` does; the
        // tool stays for an older native core or a refused call.
        if (RustNativeCore.TryFlushDnsCache(out int flushCode) && flushCode == 0) return;
        await RequireCommandSuccessAsync("ipconfig.exe", "/flushdns", TimeSpan.FromSeconds(20), token)
            .ConfigureAwait(false);
    }

    public static Task ResetWinsockAsync(CancellationToken token = default) =>
        RequireCommandSuccessAsync("netsh.exe", "winsock reset", TimeSpan.FromSeconds(30), token);

    public static Task RetrimAllAsync(CancellationToken token = default) =>
        RequireCommandSuccessAsync("defrag.exe", "/C /L /O /U", TimeSpan.FromMinutes(20), token);

    private static async Task RequireCommandSuccessAsync(string file, string arguments, TimeSpan timeout, CancellationToken token)
    {
        var result = await ProcessRunner.RunAsync(file, arguments, timeout, token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException($"{file} skončil kódem {result.ExitCode}: {(result.StdErr + result.StdOut).Trim()}");
    }
    public static async Task RunSfcAsync(CancellationToken token = default(CancellationToken))
    {
        await WorkerClientService.RunAsync<WorkerAck>("sfc", timeout: TimeSpan.FromMinutes(35), token: token).ConfigureAwait(false);
    }

    public static async Task RunDismRepairAsync(CancellationToken token = default(CancellationToken))
    {
        await WorkerClientService.RunAsync<WorkerAck>("dism-repair", timeout: TimeSpan.FromMinutes(50), token: token).ConfigureAwait(false);
    }
}
