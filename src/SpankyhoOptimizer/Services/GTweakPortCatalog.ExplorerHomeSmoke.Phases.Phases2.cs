using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunExplorerHomeFaultCasesAsyncPhase2(ExplorerHomeSmokeState state)
    {
        state.BeforeWrite = state.Writes;
        bool captureFailed = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true,
                _ => throw new IOException("injected receipt disk failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureFailed = true; }
        ExplorerHomeSmokeCheck(captureFailed && state.Writes == state.BeforeWrite && state.Restores == 3,
              "backup persistence fail closed");

        // 11. OFF with a missing receipt never silently deletes user settings.
        bool missingOriginal = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(false, state.Capture, state.Write,
                _ => throw new InvalidOperationException("no ownership receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { missingOriginal = true; }
        ExplorerHomeSmokeCheck(missingOriginal && state.Writes == state.BeforeWrite, "missing receipt OFF");

        // 12. Preserve both original mutation and state.Restore exceptions.
        bool bothFailed = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry failure"),
                _ => throw new UnauthorizedAccessException("injected restore failure"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            bothFailed = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        await RunExplorerHomeFaultCasesAsyncPhase(state, bothFailed);
    }
}

