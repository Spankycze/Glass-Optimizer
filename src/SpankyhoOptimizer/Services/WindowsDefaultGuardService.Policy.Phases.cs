using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    private static void CheckPolicyCancelledProbes()
    {
        // A cancelled AI navigation must skip even the first registry/NIC probe.
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            bool stopped = false;
            try { _ = ScanReadOnly(cancelled.Token); }
            catch (OperationCanceledException) { stopped = true; }
            if (!stopped)
                throw new InvalidOperationException("Cancelled AI registry scan did not stop before probing.");
            stopped = false;
            try { _ = NativeNicTuningService.ReadRealtekGreenEthernetStatus(cancelled.Token); }
            catch (OperationCanceledException) { stopped = true; }
            if (!stopped)
                throw new InvalidOperationException("Cancelled Green Ethernet probe did not stop before discovery.");
        }
    }

    private static void CheckPolicyRegistryCases(IReadOnlyDictionary<string, Rule> byName)
    {
        if (ServiceShutdownDefaultMs != 5000 ||
            ServiceShutdownDefaultText != ServiceShutdownDefaultMs.ToString(CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Windows shutdown timeout default consistency failed.");
        if (!ShouldRestore(byName["AutoEndTasks"], "1", RegistryValueKind.String) ||
            !ShouldRestore(byName["AutoEndTasks"], "0", RegistryValueKind.String) ||
            ShouldRestore(byName["AutoEndTasks"], null, null) ||
            ShouldRestore(byName["AutoEndTasks"], 1, RegistryValueKind.DWord) ||
            ShouldRestore(byName["HungAppTimeout"], new byte[] { 1, 2 }, RegistryValueKind.Binary) ||
            !ShouldRestore(byName["HungAppTimeout"], "2000", RegistryValueKind.String) ||
            !ShouldRestore(byName["HungAppTimeout"], "10000", RegistryValueKind.String) ||
            !ShouldRestore(byName["WaitToKillServiceTimeout"], "2000", RegistryValueKind.String) ||
            ShouldRestore(byName["WaitToKillServiceTimeout"], "5000", RegistryValueKind.String) ||
            ShouldRestore(byName["WaitToKillServiceTimeout"], 2000, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["TdrDelay"], 10, RegistryValueKind.DWord) ||
            ShouldRestore(byName["TdrDelay"], null, null) ||
            ShouldRestore(byName["TdrDelay"], "10", RegistryValueKind.String) ||
            ShouldRestore(byName["TdrDelay"], new byte[] { 1, 2 }, RegistryValueKind.Binary) ||
            !ShouldRestore(byName["GameDVR_FSEBehaviorMode"], 2, RegistryValueKind.DWord) ||
            ShouldRestore(byName["GameDVR_FSEBehaviorMode"], "2", RegistryValueKind.String) ||
            ShouldRestore(byName["GameDVR_FSEBehaviorMode"], 0, RegistryValueKind.DWord) ||
            ShouldRestore(byName["GPU Priority"], 8, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["GPU Priority"], 16, RegistryValueKind.DWord) ||
            ShouldRestore(byName["DisablePagingExecutive"], 0, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["DisablePagingExecutive"], 1, RegistryValueKind.DWord) ||
            ShouldRestore(byName["LargeSystemCache"], 0, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["LargeSystemCache"], 1, RegistryValueKind.DWord) ||
            ShouldRestore(byName["SystemResponsiveness"], 20, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["SystemResponsiveness"], 10, RegistryValueKind.DWord) ||
            !ShouldRestore(byName["SvcHostSplitThresholdInKB"], -1, RegistryValueKind.DWord) ||
            ShouldRestore(byName["SvcHostSplitThresholdInKB"], 0x380000, RegistryValueKind.DWord) ||
            ShouldRestore(byName["SvcHostSplitThresholdInKB"], null, null) ||
            ShouldRestore(byName["SvcHostSplitThresholdInKB"], "4294967295", RegistryValueKind.String))
            throw new InvalidOperationException("Windows default guard decision policy failed.");

        // Read-only UI must not mislabel an inaccessible registry key as default.
        if (FormatReadOnlyValue(byName["SvcHostSplitThresholdInKB"], false, null, null) != "(nezjištěno)" ||
            FormatReadOnlyValue(byName["SvcHostSplitThresholdInKB"], true, null, null) != "(Windows default)" ||
            FormatReadOnlyValue(byName["SvcHostSplitThresholdInKB"], true, -1, RegistryValueKind.DWord) != "0xFFFFFFFF" ||
            FormatReadOnlyValue(byName["SvcHostSplitThresholdInKB"], true, 0x380000, RegistryValueKind.DWord) != "0x00380000" ||
            !FormatReadOnlyValue(byName["TdrDelay"], true, "10", RegistryValueKind.String).StartsWith("(nepodporovaný typ:", StringComparison.Ordinal))
            throw new InvalidOperationException("Default Guard read-only state classification failed.");

        // Service-host isolation override must be REMOVED (Windows-managed
        // default), never rewritten as DWORD 0 by the memory-defaults branch.
        if (!RestoresByRemovingValue(byName["SvcHostSplitThresholdInKB"]) ||
            RestoresByRemovingValue(byName["LargeSystemCache"]) ||
            RestoresByRemovingValue(byName["DisablePagingExecutive"]) ||
            !RestoresByRemovingValue(byName["TdrDelay"]) ||
            !RestoresByRemovingValue(byName["AutoEndTasks"]))
            throw new InvalidOperationException("Default Guard delete-vs-set restore policy failed.");

        // Preserve only the old, narrow RAM-size heuristic for Fixer. It
        // must never match 0xFFFFFFFF, unrelated values or unknown RAM size.
        if (!IsLegacyRamSizedSvcHostOverride(16 * 1024 * 1024, 16 * 1024 * 1024) ||
            !IsLegacyRamSizedSvcHostOverride(16 * 1024 * 1024 + 32768, 16 * 1024 * 1024) ||
            IsLegacyRamSizedSvcHostOverride(-1, 16 * 1024 * 1024) ||
            IsLegacyRamSizedSvcHostOverride(1024, 16 * 1024 * 1024) ||
            IsLegacyRamSizedSvcHostOverride(16 * 1024 * 1024, 0))
            throw new InvalidOperationException("Fixer legacy svchost recovery scope failed.");

        // Directly confirmed writes, not the before/after registry drift
        // delta, are the only honest count of changes attributable to us.
        var simulatedResult = new DefaultGuardMachineRepairResult(3, 0, 5, 0, 1);
        if (simulatedResult.AppliedChanges != 1 ||
            simulatedResult.DetectedBefore - simulatedResult.RemainingAfter == simulatedResult.AppliedChanges)
            throw new InvalidOperationException("Default Guard confirmed-write result contract failed.");

        // One or two restores in a rolling hour must not suspend ordinary
        // five-minute monitoring. Only a verified third restore pauses it.
    }

    private static DateTime CheckPolicyTimingCases()
    {
        DateTime at = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
        DateTime[] once = [at.AddMinutes(-5)];
        DateTime[] twice = [at.AddMinutes(-35), at.AddMinutes(-5)];
        DateTime[] thrice = [at.AddMinutes(-55), at.AddMinutes(-35), at.AddMinutes(-5)];
        DateTime[] expired = [at.AddHours(-2), at.AddHours(-2), at.AddMinutes(-5)];
        if (ShouldDeferRepeat(false, once, at) ||
            ShouldDeferRepeat(false, twice, at) ||
            !ShouldDeferRepeat(false, thrice, at) ||
            ShouldDeferRepeat(true, thrice, at) ||
            ShouldDeferRepeat(false, expired, at) ||
            ShouldDeferRepeat(false, null, at) ||
            !ShouldReportGreenChange(null, true) ||
            ShouldReportGreenChange(true, true) ||
            !ShouldReportGreenChange(true, false))
            throw new InvalidOperationException("Default Guard multi-restoration anti-flap or NIC log deduplication failed.");

        // Explicit Fixer must bypass auto-throttling WITHOUT bypassing the
        // current HKCU/HKLM consent check. UAC worker alone gets the validated
        // machine-only button-click snapshot; timer alone consumes auto budget.
        if (InvocationPolicy(RepairInvocation.PeriodicGuard) != (false, true) ||
            InvocationPolicy(RepairInvocation.ExplicitFixer) != (false, false) ||
            InvocationPolicy(RepairInvocation.ExplicitUacWorker) != (true, false))
            throw new InvalidOperationException("Default Guard Fixer/manual/periodic invocation policy failed.");

        // A manually confirmed repair (including Fixer) must never consume the
        // periodic Guard's three-auto-repairs/hour allowance.
        const string smokeBudgetKey = "policy-smoke/automatic-budget";
        lock (Sync)
        {
            try
            {
                RecordSuccessfulRepair(smokeBudgetKey, at, automatic: false);
                if (RecentRepairs.ContainsKey(smokeBudgetKey))
                    throw new InvalidOperationException("Manual repair consumed auto-restore budget.");
                RecordSuccessfulRepair(smokeBudgetKey, at, automatic: true);
                if (!RecentRepairs.TryGetValue(smokeBudgetKey, out var budget) || budget.Count != 1 ||
                    ShouldDeferRepeat(false, budget, at))
                    throw new InvalidOperationException("Automatic restore budget accounting failed.");
            }
            finally { RecentRepairs.Remove(smokeBudgetKey); }
        }
        return at;
    }
}

