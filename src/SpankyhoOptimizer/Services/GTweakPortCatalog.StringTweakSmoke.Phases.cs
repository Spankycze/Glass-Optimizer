using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void StringTweakSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "STRING_TWEAK_SMOKE_FAIL: " + scenario);
    }

    private static void CheckStringTweakDefinitionCases()
    {
        // 1: The real UI catalogue exposes all three unchanged IDs with
        // reversible behavior and without unnecessary UAC on HKCU targets.
        var options = UiTweaks().Take(3).ToArray();
        string[] expected =
        [
            "gt.ui.menudelay",
            "gt.ui.taskbarpreview",
            "gt.ui.cursorblink"
        ];
        StringTweakSmokeCheck(options.Length == 3 &&
              options.Select(x => x.Id).SequenceEqual(expected) &&
              options.All(x => x.RevertAsync != null &&
                               x.RevertMode == "Explicit" &&
                               !x.RequiresAdmin &&
                               !x.Recommended), "catalogue wiring");
    }

    private sealed class StringTweakSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static StringTweakSmokeState CreateStringTweakSmokeState()
    {
        var state = new StringTweakSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            StringTweakSmokeCheck(!token.IsCancellationRequested, "rollback received cancelled token");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunStringTweakMutationCasesAsync(StringTweakSmokeState state)
    {
        // 2: ON state.Captures the original, state.Writes and does not state.Restore.
        await ExecuteStringTweakMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StringTweakSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "enable");

        // 3: OFF state.Restores only, without recapturing or applying defaults.
        await ExecuteStringTweakMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        StringTweakSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "disable");

        // 4: Failed state.Write attempts restoration and preserves primary error.
        bool writeError = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry write error"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        StringTweakSmokeCheck(writeError && state.Restores == 2, "write failure rollback");

        // 5: Mismatched registry kind/value is a mutation failure.
        bool verificationError = false;
        try
        {
            await ExecuteStringTweakMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { verificationError = true; }
        StringTweakSmokeCheck(verificationError && state.Restores == 3, "readback failure rollback");
    }

    private static async Task RunStringTweakFaultCasesAsync(StringTweakSmokeState state)
    {
        await RunStringTweakFaultCases69Async(state);
        await RunStringTweakFaultCases1013Async(state);
    }
}

