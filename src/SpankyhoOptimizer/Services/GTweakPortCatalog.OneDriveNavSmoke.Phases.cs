using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void OneDriveNavSmokeCheck(bool ok, string scenario)
    {
            if (!ok)
                throw new InvalidOperationException("ONEDRIVE_NAV_SMOKE_FAIL: " + scenario);
    }

    private static void CheckOneDriveDefinitionCases()
    {
        // 1. Catalogue remains optional/manual-only and explicit reversible.
        var tweak = ExplorerOneDriveNavTweak();
        OneDriveNavSmokeCheck(tweak.Id == OneDriveNavId && tweak.Section == "ui" &&
            !tweak.Recommended && !tweak.RequiresAdmin && tweak.RestartRequired &&
            tweak.RevertMode == "Explicit" && tweak.RevertAsync is not null,
            "catalog metadata");

        // 2. Native + WOW overlay targets and backup IDs must be distinct.
        OneDriveNavSmokeCheck(OneDriveUserPaths.Length == 2 && OneDriveClassesPaths.Length == 2 &&
            OneDriveBackupIds.Length == 2 &&
            OneDriveUserPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2 &&
            OneDriveBackupIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2 &&
            OneDriveUserPaths.All(x => x.StartsWith(
                @"Software\Classes\", StringComparison.OrdinalIgnoreCase)),
            "two independent HKCU overlays");

        // 3-5. Persisted key existence must roundtrip for both and mixed views.
        var none = DecodeOneDriveNavReceipt(EncodeOneDriveNavReceipt(false, false));
        OneDriveNavSmokeCheck(!none.NativeExisted && !none.WowExisted, "both absent");
        var both = DecodeOneDriveNavReceipt(EncodeOneDriveNavReceipt(true, true));
        OneDriveNavSmokeCheck(both.NativeExisted && both.WowExisted, "both present");
        var mixed = DecodeOneDriveNavReceipt(EncodeOneDriveNavReceipt(true, false));
        OneDriveNavSmokeCheck(mixed.NativeExisted && !mixed.WowExisted, "mixed original");

        // 6. Corrupt or foreign receipts must fail closed.
        bool invalid = false;
        try { _ = DecodeOneDriveNavReceipt("onedrive-nav-v1|other-tweak|1|0"); }
        catch (InvalidDataException) { invalid = true; }
        OneDriveNavSmokeCheck(invalid, "foreign ownership receipt");

        // 7. Extra values or subkeys disallow removal; only our empty override.
        OneDriveNavSmokeCheck(CanRemoveOneDriveOverride(false, 0, false, false) &&
            CanRemoveOneDriveOverride(false, 1, false, true) &&
            !CanRemoveOneDriveOverride(true, 1, false, true) &&
            !CanRemoveOneDriveOverride(false, 1, false, false) &&
            !CanRemoveOneDriveOverride(false, 2, false, true) &&
            !CanRemoveOneDriveOverride(false, 1, true, true),
            "safe overlay deletion guard");

    }

    private sealed class OneDriveNavSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static OneDriveNavSmokeState CreateOneDriveNavSmokeState()
    {
        var state = new OneDriveNavSmokeState();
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
        state.Restore = ct =>
        {
            OneDriveNavSmokeCheck(!ct.IsCancellationRequested, "rollback cancelled");
            state.Restores++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunOneDriveMutationCasesAsync(OneDriveNavSmokeState state)
    {
        // 8. ON must state.Capture initial originals before applying overrides.
        await ExecuteOneDriveNavMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        OneDriveNavSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "enable");

        // 9. OFF state.Restores, not synthetic pinned=1 state.Writes or new state.Captures.
        await ExecuteOneDriveNavMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        OneDriveNavSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "restore OFF");

        // 10. Partial second-view write requires recovery.
        bool writeError = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated WOW view write fault"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        OneDriveNavSmokeCheck(writeError && state.Restores == 2, "partial write rollback");

        // 11. Type/readback verification errors also trigger recovery.
        bool verification = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("simulated DWORD mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { verification = true; }
        OneDriveNavSmokeCheck(verification && state.Restores == 3, "readback rollback");

        // 12. Receipt or backup state.Capture failure stops the first registry write.
        state.OldWrites = state.Writes;
        bool captureError = false;
        try
        {
            await ExecuteOneDriveNavMutationAsync(true,
                _ => throw new IOException("simulated backup write failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureError = true; }
        OneDriveNavSmokeCheck(captureError && state.Writes == state.OldWrites && state.Restores == 3,
            "capture fail closed");
    }
}

