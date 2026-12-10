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
    // Pure regression: synthetic objects only, no registry, filesystem or services.
    public static string RunPolicySmoke()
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
        var byName = Rules.ToDictionary(r => r.Name, StringComparer.Ordinal);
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
        if (!DescribeAutoRestoreAction(true, true, true).Contains("dočasně pozastavena", StringComparison.Ordinal) ||
            DescribeAutoRestoreAction(true, true, false) != "automatická obnova povolena" ||
            !DescribeAutoRestoreAction(true, false, true).Contains("čeká na správce", StringComparison.Ordinal) ||
            DescribeAutoRestoreAction(false, true, true) != "bez povolení opravy")
            throw new InvalidOperationException("AI anti-flap pause explanation is misleading.");

        // Journal preparation is NOT evidence of a committed repair. The
        // outcome receipt has the same OperationId and arrives after readback.
        var prepared = new BackupRecord(at, "gpu-tdr", "LocalMachine",
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDelay",
            RegistryValueKind.DWord.ToString(), "10", "Remove override");
        var appliedReceipt = prepared with { Phase = "Applied" };
        if (prepared.Phase != "Prepared" || appliedReceipt.Phase != "Applied" ||
            prepared.OperationId != appliedReceipt.OperationId ||
            prepared.OldValue != appliedReceipt.OldValue ||
            !JsonSerializer.Serialize(appliedReceipt).Contains("\"OperationId\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Default Guard write-ahead journal receipt contract failed.");

        // Pure machine readback tests: absence is healthy, unexpected types
        // and inaccessible keys are UNVERIFIED rather than successful repairs.
        if (AssessMachineValue(byName["TdrDelay"], true, null, null) != RegistryAssessment.Healthy ||
            AssessMachineValue(byName["TdrDelay"], true, 10, RegistryValueKind.DWord) != RegistryAssessment.Drift ||
            AssessMachineValue(byName["TdrDelay"], true, "10", RegistryValueKind.String) != RegistryAssessment.Unverified ||
            AssessMachineValue(byName["TdrDelay"], false, null, null) != RegistryAssessment.Unverified ||
            AssessMachineValue(byName["WaitToKillServiceTimeout"], true, "5000", RegistryValueKind.String) != RegistryAssessment.Healthy ||
            AssessMachineValue(byName["WaitToKillServiceTimeout"], true, "2000", RegistryValueKind.String) != RegistryAssessment.Drift ||
            AssessMachineValue(byName["GPU Priority"], true, new byte[] { 1, 2 }, RegistryValueKind.Binary) != RegistryAssessment.Unverified)
            throw new InvalidOperationException("Default Guard unknown-status readback classification failed.");

        // The AI dashboard must count ALL actual Guard rules, not just the
        // original four showcased values. Missing findings are unverified,
        // never counted as healthy; Green Ethernet is a separate read-only NIC.
        if (Rules.Length != 11 || AvailableGroups.Length != 8 ||
            Rules.Any(rule => !AvailableGroups.Any(g => g.Id == rule.GroupId)))
            throw new InvalidOperationException("Registry dashboard group/rule inventory drifted.");
        var aiEvidence = DescribeAiWindowsRegistryHealth(
        [
            new("gpu-tdr", "TdrDelay", "10", true, true),
            new("mmcss-defaults", "SystemResponsiveness", "10", true, true),
            new("service-shutdown", "WaitToKillServiceTimeout", "2000", true, true),
            new("memory-defaults", "SvcHostSplitThresholdInKB", "(nezjištěno)", true, false)
        ], elevated: false);
        if (!aiEvidence.Contains("0/11 v pořádku, 3 odchylek, 8 neověřeno", StringComparison.Ordinal) ||
            !aiEvidence.Contains("Green Ethernet: stav neověřen", StringComparison.Ordinal) ||
            !aiEvidence.Contains("čeká na správce / ruční UAC", StringComparison.Ordinal) ||
            !aiEvidence.Contains("SvcHostSplitThresholdInKB: neověřeno", StringComparison.Ordinal))
            throw new InvalidOperationException("AI Windows registry incomplete-evidence policy failed.");
        var completeEvidence = DescribeAiWindowsRegistryHealth(
            Rules.Select(rule => new Finding(rule.GroupId, rule.Name,
                "(výchozí)", false, false)).ToArray(), elevated: false);
        if (!completeEvidence.Contains("11/11 v pořádku, 0 odchylek, 0 neověřeno", StringComparison.Ordinal) ||
            Rules.Any(rule => !completeEvidence.Contains(rule.Name + ": OK", StringComparison.Ordinal)))
            throw new InvalidOperationException("AI Windows registry complete-evidence policy failed.");
        // Without elevation, approved HKCU repairs are actionable; HKLM
        // repairs must still ask for administrator privileges.
        var mixedPrivilegeEvidence = DescribeAiWindowsRegistryHealth(
        [
            new("app-shutdown", "AutoEndTasks", "1", true, true),
            new("gpu-tdr", "TdrDelay", "10", true, true)
        ], elevated: false);
        if (!mixedPrivilegeEvidence.Contains("AutoEndTasks: odchylka 1 → bez agresivního AutoEndTasks=1 (automatická obnova povolena)", StringComparison.Ordinal) ||
            !mixedPrivilegeEvidence.Contains("TdrDelay: odchylka 10 → Windows Default (bez ručního přepisu) (čeká na správce / ruční UAC)", StringComparison.Ordinal))
            throw new InvalidOperationException("AI registry HKCU/HKLM permission explanation failed.");

        // A validated explicit UAC snapshot must not depend on which user's
        // LocalAppData contains the auto-monitor consent file. Ordinary timer
        // repairs MUST stop immediately if the current approval was revoked.
        var requested = new HashSet<string>(StringComparer.Ordinal) { "gpu-tdr" };
        var revoked = new HashSet<string>(StringComparer.Ordinal);
        if (!ShouldApplyWithConsent(true, "gpu-tdr", requested, revoked) ||
            ShouldApplyWithConsent(false, "gpu-tdr", requested, revoked) ||
            !ShouldApplyWithConsent(false, "gpu-tdr", requested, requested) ||
            ShouldApplyWithConsent(true, "mmcss-defaults", requested, requested))
            throw new InvalidOperationException("Default Guard approval snapshot/revocation rules failed.");

        var machine = ValidateMachineGroupRequest(
            new DefaultGuardMachineRepairRequest(["gpu-tdr", "gpu-priority", "mmcss-defaults"]));
        if (machine.Count != 3 || machine.Contains("app-shutdown") ||
            !WorkerPrivilegePolicy.RequiresElevation("default-guard-repair") ||
            !WorkerHostService.IsHandledAction("default-guard-repair") ||
            !WorkerPrivilegePolicy.RequiresElevation("green-ethernet-disable") ||
            !WorkerHostService.IsHandledAction("green-ethernet-disable"))
            throw new InvalidOperationException("Privileged Default Guard / NIC worker wiring failed.");
        foreach (string invalid in new[] { "app-shutdown", "green-ethernet", "unknown-action" })
        {
            bool blocked = false;
            try { ValidateMachineGroupRequest(new DefaultGuardMachineRepairRequest([invalid])); }
            catch (ArgumentException) { blocked = true; }
            if (!blocked) throw new InvalidOperationException("Unsafe worker scope was accepted: " + invalid);
        }
        // The Realtek advanced-property provider supplies display/registry
        // values in parallel. Localized labels must map by DWORD code, not
        // by hard-coded English "Disabled". Invalid/ambiguous maps fail closed.
        if (NativeNicTuningService.SelectGreenEthernetDisabledDisplayValue(
                ["Aktivováno", "Vypnuto"], ["1", "0"]) != "Vypnuto" ||
            NativeNicTuningService.SelectGreenEthernetDisabledDisplayValue(
                ["Off", "On"], ["0", "1"]) != "Off")
            throw new InvalidOperationException("Localized Green Ethernet target mapping failed.");
        foreach ((string[] display, string[] registry) invalid in new[]
        {
            (new[] { "Off" }, new[] { "1" }),
            (new[] { "Off", "Off again" }, new[] { "0", "0" }),
            (new[] { "Off" }, new[] { "0", "1" })
        })
        {
            bool rejected = false;
            try { _ = NativeNicTuningService.SelectGreenEthernetDisabledDisplayValue(invalid.display, invalid.registry); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException("Unsafe Green Ethernet target mapping was accepted.");
        }
        if (NativeNicTuningService.DecodeGreenEthernetRegistryValue("0") != "Disabled" ||
            NativeNicTuningService.DecodeGreenEthernetRegistryValue("1") != "Enabled" ||
            NativeNicTuningService.DecodeGreenEthernetRegistryValue("unknown") != null ||
            NativeNicTuningService.DecodeGreenEthernetRegistryValue(null) != null ||
            Rules.Any(r => r.Key.Contains("Services\\", StringComparison.OrdinalIgnoreCase) ||
                           r.Name is "NetworkThrottlingIndex" or "HwSchMode" or "EnableVirtualizationBasedSecurity") ||
            AvailableGroups.Length != 8 || Rules.Length != 11 ||
            AvailableGroups.Select(g => g.Id).Distinct().Count() != 8 ||
            !NeedsAdministrator("gpu-priority") ||
            !NeedsAdministrator("service-shutdown") ||
            NeedsAdministrator("app-shutdown") ||
            NeedsAdministrator("green-ethernet"))
            throw new InvalidOperationException("Windows default guard allowlist expanded unexpectedly.");
        return "WINDOWS_DEFAULT_GUARD_POLICY_SMOKE_OK groups=8 rules=11 noWindowsWrites=true";
    }

    private static RegistryValueKind? GetValueKindSafe(this RegistryKey key, string name)
    {
        try { return key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) ?
            key.GetValueKind(name) : null; }
        catch (IOException) { return null; }
    }

    // The native point read answers value, type and absence with one key open and
    // one query, while GetValueKindSafe above enumerates every value name of the
    // key merely to prove this one name is present. A key the native core could
    // not open, or a value whose bytes contradict its declared type, is no
    // verdict at all, so the managed reader stays in charge there rather than an
    // unreadable key being mistaken for a deleted setting.
    private static (bool KeyExists, object? Current, RegistryValueKind? Kind) ReadRuleValue(Rule rule)
    {
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            rule.Hive, RegistryView.Registry64, rule.Key, rule.Name);
        if (reading is { } answer)
            return answer.Present
                ? (true, answer.Value, (RegistryValueKind)answer.Kind)
                : (true, null, null);
        using RegistryKey hive = RegistryKey.OpenBaseKey(rule.Hive, RegistryView.Registry64);
        using RegistryKey? key = hive.OpenSubKey(rule.Key, writable: false);
        return (key != null,
            key?.GetValue(rule.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
            key?.GetValueKindSafe(rule.Name));
    }
}
