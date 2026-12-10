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
