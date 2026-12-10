using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunSpeechMutationCasesAsyncPhase(SpeechModelSmokeState state)
    {
        state.Current = 1; state.Original = null; state.Recorded = false;
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Original == 1 && state.Current == 0, "repeat ON first original");
        await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current == 1, "repeat ON then restore");

        // 16. Failed first-activation receipt storage blocks any policy write.
        state.OldApplies = state.Applies;
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true,
                _ => throw new IOException("atomic receipt failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Applies == state.OldApplies, "durable receipt failure");

        // 17. OFF with missing state.Original refuses to invent a setting.
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("no receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Applies == state.OldApplies, "no original fails closed");
    }
}
