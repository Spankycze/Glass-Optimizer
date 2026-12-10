using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void StoreUpdatesSmokeCheck(bool ok, string caseName)
    {
        if (!ok) throw new InvalidOperationException(
            "STORE_UPDATES_SMOKE_FAIL: " + caseName);
    }

    private static void CheckStoreDefinitionCases()
    {
        // 1. Security and UI contract: advanced opt-in only, stable ID.
        TweakDefinition tweak = StoreAutoUpdateTweak();
        StoreUpdatesSmokeCheck(tweak.Id == StoreUpdatesId && tweak.Section == "system" &&
              tweak.Group == "Microsoft Store" && tweak.Risk == TweakRisk.Advanced &&
              !tweak.Recommended && tweak.RequiresAdmin && !tweak.RestartRequired &&
              tweak.RegistryHive == RegistryHive.LocalMachine &&
              tweak.RegistryPath == StoreUpdatesKey &&
              tweak.RegistryValueName == StoreUpdatesValue &&
              tweak.RegistryEnabledValue == 2 &&
              tweak.RevertAsync is not null && tweak.RevertMode == "OriginalRegistryValue" &&
              !string.IsNullOrWhiteSpace(tweak.Warning),
              "advanced opt-in policy metadata");

        // 2. Never reuse the old generic-factory backup ID.
        StoreUpdatesSmokeCheck(StoreUpdatesBackupId == "gt.sys.storeautoupdate.original-v1" &&
              StoreUpdatesBackupId != StoreUpdatesId, "versioned original backup ID");

        // 3-6. Receipt distinguishes absent key, empty key and original DWORD.
        StoreUpdateOriginal absent = DecodeStoreUpdateOriginal(
            EncodeStoreUpdateOriginal(new StoreUpdateOriginal(false, false, 0)));
        StoreUpdatesSmokeCheck(!absent.KeyExisted && !absent.ValueExisted, "originally absent key");
        StoreUpdateOriginal empty = DecodeStoreUpdateOriginal(
            EncodeStoreUpdateOriginal(new StoreUpdateOriginal(true, false, 0)));
        StoreUpdatesSmokeCheck(empty.KeyExisted && !empty.ValueExisted, "originally absent value");
        StoreUpdateOriginal automatic = DecodeStoreUpdateOriginal(
            EncodeStoreUpdateOriginal(new StoreUpdateOriginal(true, true, 4)));
        StoreUpdatesSmokeCheck(automatic.KeyExisted && automatic.ValueExisted && automatic.Value == 4,
              "original automatic updates");
        StoreUpdateOriginal other = DecodeStoreUpdateOriginal(
            EncodeStoreUpdateOriginal(new StoreUpdateOriginal(true, true, 3)));
        StoreUpdatesSmokeCheck(other.Value == 3, "other original DWORD");

        // 7-9. Reject foreign, inconsistent, malformed ownership receipts.
        bool malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|foreign|1|1|4"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "foreign receipt");
        malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|gt.sys.storeautoupdate|0|1|4"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "impossible original key state");
        malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|gt.sys.storeautoupdate|1|1|NaN"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "invalid value snapshot");

        // 10. Disabled policy is only exact DWORD=2, not a string or missing.
        StoreUpdatesSmokeCheck(IsStoreUpdatePolicyDisabled(true, RegistryValueKind.DWord, 2) &&
              !IsStoreUpdatePolicyDisabled(true, RegistryValueKind.String, "2") &&
              !IsStoreUpdatePolicyDisabled(true, RegistryValueKind.DWord, 4) &&
              !IsStoreUpdatePolicyDisabled(false, RegistryValueKind.None, null),
              "strict policy type and value");

        // 11. No deletion of foreign values/subkeys or non-owned Store keys.
        StoreUpdatesSmokeCheck(CanDeleteOwnedStorePolicyKey(false, false, 0, false, false) &&
              CanDeleteOwnedStorePolicyKey(false, true, 1, false, true) &&
              !CanDeleteOwnedStorePolicyKey(true, true, 1, false, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 1, true, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 2, false, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 0, false, false) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 1, false, false),
              "owned key deletion guard");

        // 12. Exact original state comparison is idempotent and detects
        // any externally added key or changed setting.
        StoreUpdatesSmokeCheck(StoreOriginalMatches(automatic, new StoreUpdateOriginal(true, true, 4)) &&
              !StoreOriginalMatches(automatic, new StoreUpdateOriginal(true, true, 2)) &&
              !StoreOriginalMatches(absent, new StoreUpdateOriginal(true, false, 0)),
              "original state match");

    }

    private sealed class StoreUpdatesSmokeState
    {
        internal int CaptureCount { get; set; }
        internal int WriteCount { get; set; }
        internal int RestoreCount { get; set; }
        internal int? Current { get; set; } = 4;
        internal int? OriginalValue { get; set; }
        internal bool OriginalStored { get; set; }
        internal bool Fault { get; set; }
        internal int WritesBefore { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static StoreUpdatesSmokeState CreateStoreUpdatesSmokeState()
    {
        var state = new StoreUpdatesSmokeState();
        state.Capture = ct =>
        {
            StoreUpdatesSmokeCheck(!ct.IsCancellationRequested, "capture token cancelled");
            state.CaptureCount++;
            if (!state.OriginalStored)
            {
                state.OriginalValue = state.Current;
                state.OriginalStored = true;
            }
            return Task.CompletedTask;
        };
        state.Apply = ct =>
        {
            StoreUpdatesSmokeCheck(!ct.IsCancellationRequested, "apply token cancelled");
            state.WriteCount++;
            state.Current = 2;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            StoreUpdatesSmokeCheck(!ct.IsCancellationRequested, "restore token cancelled");
            state.RestoreCount++;
            if (!state.OriginalStored)
                throw new InvalidOperationException("Missing original in fake backup");
            state.Current = state.OriginalValue;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunStoreMutationCasesAsync(StoreUpdatesSmokeState state)
    {
        // 13-14. 4 -> 2 -> 4 without forcing synthetic default 4 on OFF.
        await ExecuteStoreUpdatesMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        StoreUpdatesSmokeCheck(state.Current == 2 && state.OriginalValue == 4 &&
              state.CaptureCount == 1 && state.WriteCount == 1 && state.RestoreCount == 0, "enable Store policy");
        await ExecuteStoreUpdatesMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        StoreUpdatesSmokeCheck(state.Current == 4 && state.WriteCount == 1 && state.CaptureCount == 1 && state.RestoreCount == 1,
              "restore original policy");

        // 15. An originally missing value stays missing on OFF.
        state.Current = null; state.OriginalStored = false; state.OriginalValue = null;
        await ExecuteStoreUpdatesMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteStoreUpdatesMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        StoreUpdatesSmokeCheck(state.Current is null && state.OriginalValue is null, "originally absent DWORD");

        // 16. Repeated ON retains first original snapshot.
        state.Current = 4; state.OriginalStored = false; state.OriginalValue = null;
        await ExecuteStoreUpdatesMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteStoreUpdatesMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        StoreUpdatesSmokeCheck(state.OriginalValue == 4 && state.Current == 2, "repeat ON original preserved");
        await ExecuteStoreUpdatesMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        StoreUpdatesSmokeCheck(state.Current == 4, "repeat original restored");
    }
}

