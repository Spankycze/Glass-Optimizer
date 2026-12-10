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

    private static void CheckPolicyBackupEvidenceCases(DateTime at, IReadOnlyDictionary<string, Rule> byName)
    {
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
    }

    private static void CheckPolicyConsentCases()
    {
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
    }
}

