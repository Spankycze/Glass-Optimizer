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

    private static void CheckPolicyRegistryCasesPhase(IReadOnlyDictionary<string, Rule> byName)
    {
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
}
