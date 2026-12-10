using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{
    internal enum MissingValueRestoreAction
    {
        AlreadyRestored,
        RemoveOnlyValue,
        RemoveOwnedLeaf,
        Refuse
    }

    // Use a nullable original key-presence field. Historical records lacked it:
    // an unknown original key MUST NOT be deleted as though app-owned.
    internal static MissingValueRestoreAction PlanMissingValueRestore(
        bool? originalKeyExisted, bool currentKeyExisted, bool targetValueExisted,
        int currentValueCount, bool hasSubkeys, bool? valueMatchesExpected = null)
    {
        if (RustNativeCore.TryPlanMissingValueRestore(
                originalKeyExisted, currentKeyExisted, targetValueExisted,
                currentValueCount, hasSubkeys, valueMatchesExpected, out MissingValueRestoreAction nativeAction))
            return nativeAction;

        if (!currentKeyExisted)
            return originalKeyExisted == true
                ? MissingValueRestoreAction.Refuse
                : MissingValueRestoreAction.AlreadyRestored;

        if (currentValueCount < 0 ||
            (targetValueExisted && currentValueCount < 1))
            return MissingValueRestoreAction.Refuse;

        // If the current DWORD differs from the value THIS operation wrote,
        // it may belong to an external writer. Do not remove it.
        if (targetValueExisted && valueMatchesExpected == false)
            return MissingValueRestoreAction.Refuse;

        if (originalKeyExisted == false)
            return targetValueExisted && currentValueCount == 1 && !hasSubkeys &&
                   valueMatchesExpected == true
                ? MissingValueRestoreAction.RemoveOwnedLeaf
                : MissingValueRestoreAction.Refuse;

        return targetValueExisted
            ? MissingValueRestoreAction.RemoveOnlyValue
            : MissingValueRestoreAction.AlreadyRestored;
    }

    internal static bool? MatchesExpectedAppliedDword(
        RegistryValueKind kind, object? current, int? expectedAppliedDword)
    {
        if (RustNativeCore.TryMatchesExpectedAppliedDword(kind, current, expectedAppliedDword, out bool? nativeMatches))
            return nativeMatches;

        if (expectedAppliedDword is not int expected)
            return null;
        return kind == RegistryValueKind.DWord &&
            current is int actual && actual == expected;
    }

    private static bool? CheckCurrentAppliedDword(
        RegistryKey? key, string valueName, int? expectedAppliedDword)
    {
        if (expectedAppliedDword is null) return null;
        if (key is null ||
            !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
            return false;
        return MatchesExpectedAppliedDword(
            key.GetValueKind(valueName),
            key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
            expectedAppliedDword);
    }
    private static bool RestoreOriginallyMissingValue(
        RegistryKey baseKey, RegistryBackupValue original, int? expectedAppliedDword)
    {
        using RegistryKey? existing = baseKey.OpenSubKey(original.Path, writable: false);
        string[] values = existing?.GetValueNames() ?? Array.Empty<string>();
        bool targetPresent = values.Contains(
            original.Name, StringComparer.OrdinalIgnoreCase);
        bool hasSubkeys = existing is not null &&
                          existing.GetSubKeyNames().Length > 0;
        MissingValueRestoreAction action = PlanMissingValueRestore(
            original.KeyExisted, existing is not null,
            targetPresent, values.Length, hasSubkeys,
            targetPresent ? CheckCurrentAppliedDword(existing, original.Name, expectedAppliedDword) : null);

        return RestoreOriginallyMissingValuePhase(baseKey, original, expectedAppliedDword, existing, action);
    }
}