using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{
    // Both checks happen WITHIN the exclusive ownership transaction. The
    // caller checked the plan before waiting for the lease, but the user may
    // have selected another Windows scheme while the queue was blocked.
    // Never force /setactive back to the stale plan. If the plan switches
    // after native writes, compensate before releasing the lease.
    internal static Task<bool> RunPlanScopedPowerMutationAsync(
        string ownershipPath,
        string expectedPlan,
        Func<string?> currentActivePlan,
        Func<CancellationToken, Task<bool>> mutate,
        Func<CancellationToken, Task> refresh,
        Func<CancellationToken, Task> rollback,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPlan);
        ArgumentNullException.ThrowIfNull(currentActivePlan);
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(refresh);
        return RunPowerMutationWithRollbackAsync(
            ownershipPath,
            async ct =>
            {
                if (!string.Equals(currentActivePlan(), expectedPlan, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!await mutate(ct).ConfigureAwait(false))
                    return false;
                if (!string.Equals(currentActivePlan(), expectedPlan, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Active Windows power plan switched during AI mutation");
                await refresh(ct).ConfigureAwait(false);
                return true;
            },
            rollback, token);
    }

    // Any compensation must run before we release the ownership lease.
    // Otherwise another host could commit a valid change between the failed
    // apply and our rollback, which would then silently revert their work.
    // Failure to acquire the lease never invokes rollback.
    internal static Task<T> RunPowerMutationWithRollbackAsync<T>(
        string ownershipPath,
        Func<CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task> rollback,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(rollback);
        return RunAiPowerTransactionAsync(ownershipPath, async ct =>
        {
            try { return await operation(ct).ConfigureAwait(false); }
            catch (Exception failure)
            {
                using var compensation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    await rollback(compensation.Token).ConfigureAwait(false);
                }
                catch (Exception compensationFailure)
                {
                    // Bez původní příčiny by volající viděl jen nezdařený návrat
                    // a dovozoval by, že zápis vůbec neproběhl – tedy že plán je
                    // čistý. Původní výjimka zůstává InnerException.
                    throw new InvalidOperationException(
                        $"Výkonová mutace selhala a nepodařil se ani její návrat: {failure.Message}; {compensationFailure.Message}",
                        failure);
                }
                throw;
            }
        }, token);
    }

    private static bool TryGetActiveSpankyScheme(out string? activeGuid)
    {
        activeGuid = null;
        const string root = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
        bool faulted = false;

        try
        {
            using RegistryKey? schemes = Registry.LocalMachine.OpenSubKey(root);
            if (schemes == null) return false;

            activeGuid = schemes.GetValue("ActivePowerScheme")?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(activeGuid)) return false;

            using RegistryKey? active = schemes.OpenSubKey(activeGuid);
            string name = active?.GetValue("FriendlyName")?.ToString() ?? string.Empty;
            return name.Contains("Spankyho Performance", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            faulted = true;
            activeGuid = null;
            if (Interlocked.Exchange(ref _activeSchemeFaultReported, 1) == 0)
                LogService.Error("power", "AI_POWER_ACTIVE_SCHEME_UNREADABLE " + ex.Message, ex);
            return false;
        }
        finally
        {
            if (!faulted) Interlocked.Exchange(ref _activeSchemeFaultReported, 0);
        }
    }

    private static bool TryReadAcSetting(string guid, string setting, out int value)
    {
        value = 0;
        if (Guid.TryParse(guid, out Guid schemeGuid) &&
            Guid.TryParse(CpuSubgroup, out Guid subgroupGuid) &&
            Guid.TryParse(setting, out Guid settingGuid) &&
            RustNativeCore.TryReadAcPowerValueIndex(schemeGuid, subgroupGuid, settingGuid, out uint nativeValue) &&
            nativeValue <= int.MaxValue)
        {
            value = (int)nativeValue;
            Interlocked.Exchange(ref _acSettingFaultReported, 0);
            return true;
        }

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{guid}\{CpuSubgroup}\{setting}");
            object? raw = key?.GetValue("ACSettingIndex");
            // Registrová odpověď dorazila, tedy i absence je čistý výsledek:
            // značka se musí smazat, aby příští skutečné selhání bylo slyšet.
            Interlocked.Exchange(ref _acSettingFaultReported, 0);
            if (raw == null) return false;
            int read = Convert.ToInt32(raw);
            // Stejná horní hranice jako u nativní větve: ten samý uložený DWORD
            // se v registru jeví jako -1 a powercfg by -1 při obnově odmítl.
            if (read < 0) return false;
            value = read;
            return true;
        }
        catch (Exception ex)
        {
            // Výjimka není totéž jako „přepětí v plánu nemá": volající dostane
            // stejnou odpověď, ale bez této značky zůstane nečitelný registr
            // vysvětlen jako „tuhle páku nikdo neřídí". Hraniční značka,
            // protože se čtení opakuje každý tick.
            if (Interlocked.Exchange(ref _acSettingFaultReported, 1) == 0)
                LogService.Error("power", "AI_POWER_AC_SETTING_UNREADABLE " + ex.Message, ex);
            return false;
        }
    }

    // Process names are immutable for a running PID. Reuse an existing name
    // on ordinary CPU-delta samples, but detect recycled PID resets and force
    // periodic full refresh. New PIDs (including newly launched games) always
    // resolve their actual process name immediately.
    internal static bool CanReuseProcessName(TimeSpan currentCpu,
        AdaptiveProcessCpuSample previous, bool forceRefresh) =>
        !forceRefresh && !string.IsNullOrEmpty(previous.Name) && currentCpu >= previous.Cpu;

    // Read-only native snapshot benchmark: old every-PID ProcessName vs
    // same snapshots with previous-cycle name reuse. No process manipulation.
    internal static string RunProcessNameReuseSmoke()
    {
        var synthetic = new AdaptiveProcessCpuSample(TimeSpan.FromSeconds(4), "DiabloImmortal");
        if (!CanReuseProcessName(TimeSpan.FromSeconds(5), synthetic, false) ||
            CanReuseProcessName(TimeSpan.FromSeconds(3), synthetic, false) ||
            CanReuseProcessName(TimeSpan.FromSeconds(5), synthetic, true) ||
            CanReuseProcessName(TimeSpan.FromSeconds(5),
                new AdaptiveProcessCpuSample(TimeSpan.Zero, ""), false))
            throw new InvalidOperationException("PID name-cache reuse/refresh policy regressed.");

        const int rounds = 16;
        static (double Ms, long Bytes, int NativeReads, int Reused, int Snapshots)
            Measure(bool cache)
        {
            var previous = new Dictionary<int, AdaptiveProcessCpuSample>(256);
            var next = new Dictionary<int, AdaptiveProcessCpuSample>(256);
            int nativeReads = 0, reused = 0, snapshots = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            for (int round = 0; round < rounds; round++)
            {
                next.Clear();
                Process[] processes = Process.GetProcesses();
                try
                {
                    snapshots++;
                    foreach (Process process in processes)
                    {
                        try
                        {
                            int pid = process.Id;
                            TimeSpan cpu = process.TotalProcessorTime;
                            bool found = previous.TryGetValue(pid, out var prior);
                            bool reuse = cache && found &&
                                CanReuseProcessName(cpu, prior, (round & 3) == 3);
                            string name = reuse ? prior.Name : process.ProcessName;
                            if (reuse) reused++; else nativeReads++;
                            next[pid] = new AdaptiveProcessCpuSample(cpu, name);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or
                            System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException) { }
                    }
                }
                finally { ProcessSnapshotCleanup.DisposeAll(processes); }
                (previous, next) = (next, previous);
            }
            return (Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - beforeBytes,
                nativeReads, reused, snapshots);
        }
        var before = Measure(false);
        var after = Measure(true);
        if (after.Reused <= 0 || after.NativeReads >= before.NativeReads ||
            after.Snapshots != rounds)
            throw new InvalidOperationException("Process name cache did not reduce native accesses.");
        return $"ADAPTIVE_PROCESS_NAME_REUSE_SMOKE_OK rounds={rounds} " +
            $"beforeNameReads={before.NativeReads} afterNameReads={after.NativeReads} " +
            $"reused={after.Reused} beforeMs={before.Ms:F3} afterMs={after.Ms:F3} " +
            $"beforeAllocatedB={before.Bytes} afterAllocatedB={after.Bytes} " +
            "newPid=fresh recycledPid=fresh periodicRefresh=4";
    }
}
