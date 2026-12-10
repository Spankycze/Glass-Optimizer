using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ExeWarningsSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "EXE_WARNINGS_SMOKE_FAIL: " + scenario);
    }

    private static void CheckExeWarningsDefinitionCases()
    {
        // 1. Security-reducing feature must stay advanced, optional and explicit.
        var feature = ExeLaunchWarningsOff();
        ExeWarningsSmokeCheck(feature.Id == ExeWarningsId && feature.Section == "system" &&
              feature.Risk == SpankyhoOptimizer.Models.TweakRisk.Advanced &&
              !feature.Recommended && feature.RequiresAdmin &&
              feature.RevertAsync is not null && feature.RevertMode == "Explicit" &&
              !string.IsNullOrWhiteSpace(feature.Warning),
              "catalog security metadata");

        // 2. Both original registry backup IDs are independent and stable.
        ExeWarningsSmokeCheck(ExeWarningsBackupIds.Length == 2 &&
              ExeWarningsBackupIds[0] == ExeWarningsId + ".lm" &&
              ExeWarningsBackupIds[1] == ExeWarningsId + ".cu",
              "original backup IDs");

        // 3-6. Durable key-presence receipts must distinguish all baselines.
        var both = DecodeExeWarningsReceipt(EncodeExeWarningsReceipt(true, true));
        ExeWarningsSmokeCheck(both.LmExisted && both.CuExisted, "both existed");
        var none = DecodeExeWarningsReceipt(EncodeExeWarningsReceipt(false, false));
        ExeWarningsSmokeCheck(!none.LmExisted && !none.CuExisted, "both absent");
        var lm = DecodeExeWarningsReceipt(EncodeExeWarningsReceipt(true, false));
        ExeWarningsSmokeCheck(lm.LmExisted && !lm.CuExisted, "only LM existed");
        var cu = DecodeExeWarningsReceipt(EncodeExeWarningsReceipt(false, true));
        ExeWarningsSmokeCheck(!cu.LmExisted && cu.CuExisted, "only CU existed");

        // 7-8. Malformed/foreign receipts must not be silently accepted.
        bool invalidReceipt = false;
        try { _ = DecodeExeWarningsReceipt("exe-launch-warnings-v1|wrong|1|0"); }
        catch (InvalidDataException) { invalidReceipt = true; }
        ExeWarningsSmokeCheck(invalidReceipt, "foreign receipt");
        invalidReceipt = false;
        try { _ = DecodeExeWarningsReceipt("exe-launch-warnings-v1|gt.sys.exelaunchwarnings|1|2"); }
        catch (InvalidDataException) { invalidReceipt = true; }
        ExeWarningsSmokeCheck(invalidReceipt, "malformed receipt");

        // 9. Both DWORD targets must agree for enabled state detection.
        ExeWarningsSmokeCheck(IsExeWarningPolicyActive(true, true) &&
              !IsExeWarningPolicyActive(true, false) &&
              !IsExeWarningPolicyActive(false, true) &&
              !IsExeWarningPolicyActive(false, false), "two target detection");

        // 10. Only app-owned key with exactly the expected DWORD can be
        // removed. Even an empty new key may be owned by another program.
        ExeWarningsSmokeCheck(CanDeleteExeWarningsCreatedKey(false, false, 0, false, false) &&
              CanDeleteExeWarningsCreatedKey(false, true, 1, false, true) &&
              !CanDeleteExeWarningsCreatedKey(true, true, 1, false, true) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 0, false, false) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 1, false, false) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 2, false, true) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 1, true, true),
              "non-destructive key ownership");

    }

    private sealed class ExeWarningsSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool Failed { get; set; }
        internal int PriorWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static ExeWarningsSmokeState CreateExeWarningsSmokeState()
    {
        var state = new ExeWarningsSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            ExeWarningsSmokeCheck(!token.IsCancellationRequested, "rollback cancelled");
            state.Restores++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunExeWarningsMutationCasesAsync(ExeWarningsSmokeState state)
    {
        // 11. ON persists originals before any write.
        await ExecuteExeWarningsMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        ExeWarningsSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "enable");

        // 12. OFF state.Restores originals without recapturing or writing defaults.
        await ExecuteExeWarningsMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        ExeWarningsSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "disable");

        // 13. Partial second HKCU mutation triggers full rollback.
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true, state.Capture,
                _ => throw new IOException("injected second-value write error"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Restores == 2, "partial write");

        // 14. Wrong kind/value readback triggers the same recovery.
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("wrong HKCU DWORD readback"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Restores == 3, "verification failure");

        // 15. Backup/receipt disk errors prevent the first registry write.
        state.PriorWrites = state.Writes;
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true,
                _ => throw new IOException("original backup failed"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Writes == state.PriorWrites && state.Restores == 3, "backup fail closed");
    }
}

