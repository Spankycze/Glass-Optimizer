using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void PcHealthSmokeCheck(bool success, string scenario)
    {
        if (!success)
            throw new InvalidOperationException(
                "PCHEALTH_MUTATION_SMOKE_FAIL: " + scenario);
    }

    private static void CheckPcHealthDefinitionCases()
    {
        // 1. Stable public ID and registry metadata with explicit restore.
        TweakDefinition feature = PcHealthTweak();
        PcHealthSmokeCheck(feature.Id == PcHealthId &&
              feature.Section == "system" && feature.Group == "Windows" &&
              feature.Risk == TweakRisk.Optional && !feature.Recommended &&
              !feature.RestartRequired && feature.RequiresAdmin &&
              feature.RegistryHive == RegistryHive.LocalMachine &&
              feature.RegistryPath == PcHealthPath &&
              feature.RegistryValueName == PcHealthValue &&
              feature.RegistryEnabledValue == 1 &&
              feature.RevertAsync is not null &&
              feature.RevertMode == "OriginalRegistryValue", "catalog");

        // 2. A separately versioned first-original avoids historic backup.
        PcHealthSmokeCheck(PcHealthBackupId == "gt.sys.pchealth.original-v1" &&
              PcHealthBackupId != PcHealthId, "versioned backup");

        // 3-6. Durable receipts distinguish absence, zero, and other DWORDs.
        PcHealthOriginal missing = DecodePcHealthOriginal(
            EncodePcHealthOriginal(new PcHealthOriginal(false, false, 0)));
        PcHealthSmokeCheck(!missing.KeyExisted && !missing.ValueExisted, "absent key");
        PcHealthOriginal noValue = DecodePcHealthOriginal(
            EncodePcHealthOriginal(new PcHealthOriginal(true, false, 0)));
        PcHealthSmokeCheck(noValue.KeyExisted && !noValue.ValueExisted, "absent value");
        PcHealthOriginal zero = DecodePcHealthOriginal(
            EncodePcHealthOriginal(new PcHealthOriginal(true, true, 0)));
        PcHealthSmokeCheck(zero.KeyExisted && zero.ValueExisted && zero.Value == 0, "original DWORD 0");
        PcHealthOriginal other = DecodePcHealthOriginal(
            EncodePcHealthOriginal(new PcHealthOriginal(true, true, 3)));
        PcHealthSmokeCheck(other.Value == 3, "original DWORD 3");

        // 7-9. Tampered/foreign/impossible receipts never pass validation.
        bool rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|foreign|1|1|0"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "foreign receipt");
        rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|gt.sys.pchealth|0|1|0"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "impossible key/value state");
        rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|gt.sys.pchealth|1|1|xyz"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "malformed DWORD");

        // 10. Equality must include key/value existence and the exact data.
        PcHealthSmokeCheck(PcHealthMatches(zero, new PcHealthOriginal(true, true, 0)) &&
              !PcHealthMatches(zero, new PcHealthOriginal(true, true, 1)) &&
              !PcHealthMatches(missing, noValue), "state equality");

        // 11. Refuse deleting originally-existing, populated, or edited keys.
        PcHealthSmokeCheck(CanRemoveOwnedPcHealthKey(false, false, 0, false, false) &&
              CanRemoveOwnedPcHealthKey(false, true, 1, false, true) &&
              !CanRemoveOwnedPcHealthKey(true, true, 1, false, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 0, false, false) &&
              !CanRemoveOwnedPcHealthKey(false, true, 2, false, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 1, true, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 1, false, false),
              "safe key ownership");

    }

    private sealed class PcHealthSmokeState
    {
        internal int? Actual { get; set; } = 0;
        internal int? Initial { get; set; }
        internal bool BackedUp { get; set; }
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static PcHealthSmokeState CreatePcHealthSmokeState()
    {
        var state = new PcHealthSmokeState();
        state.Capture = token =>
        {
            PcHealthSmokeCheck(!token.IsCancellationRequested, "backup cancellation");
            state.Captures++;
            if (!state.BackedUp)
            {
                state.Initial = state.Actual;
                state.BackedUp = true;
            }
            return Task.CompletedTask;
        };
        state.Apply = token =>
        {
            PcHealthSmokeCheck(!token.IsCancellationRequested, "apply cancellation");
            state.Writes++;
            state.Actual = 1;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            PcHealthSmokeCheck(!token.IsCancellationRequested, "restore cancellation");
            state.Restores++;
            if (!state.BackedUp)
                throw new InvalidOperationException("Missing original");
            state.Actual = state.Initial;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunPcHealthMutationCasesAsync(PcHealthSmokeState state)
    {
        // 12-13. Original 0 -> 1 -> original 0.
        await ExecutePcHealthMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PcHealthSmokeCheck(state.Actual == 1 && state.Initial == 0 && state.Captures == 1 &&
              state.Writes == 1 && state.Restores == 0, "enable");
        await ExecutePcHealthMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PcHealthSmokeCheck(state.Actual == 0 && state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "restore zero");

        // 14. Original value absence remains absent.
        state.Actual = null; state.Initial = null; state.BackedUp = false;
        await ExecutePcHealthMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecutePcHealthMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PcHealthSmokeCheck(state.Actual is null && state.Initial is null, "restore absence");

        // 15. Repeated ON never replaces the first backup baseline.
        state.Actual = 3; state.Initial = null; state.BackedUp = false;
        await ExecutePcHealthMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecutePcHealthMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PcHealthSmokeCheck(state.Actual == 1 && state.Initial == 3, "repeat ON original");
        await ExecutePcHealthMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        PcHealthSmokeCheck(state.Actual == 3, "restore original 3");
    }
}

