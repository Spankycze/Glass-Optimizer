using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunThemeFaultCasesPartAAsyncPhase(ThemeModeSmokeState state)
    {
        state.Current = 1; state.BackedUp = false; state.Original = null;
        bool badReadback = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 0;
                    throw new InvalidDataException("simulated DWORD type mismatch");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        ThemeModeSmokeCheck(badReadback && state.Current == 1, "readback rollback");

        // 13. Missing rollback after state.Write is surfaced with state.Original error.
        bool combined = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture,
                _ => throw new IOException("mutation fault"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is InvalidOperationException;
        }
        ThemeModeSmokeCheck(combined, "missing rollback and mutation combined");

        // 14. Thrown recovery exception likewise retains both failures.
        combined = false;
        try
        {
            await ExecuteThemeModeMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("verification fault"),
                _ => Task.FromException<bool>(
                    new UnauthorizedAccessException("restore denied")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combined = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is InvalidDataException &&
                       ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        ThemeModeSmokeCheck(combined, "compound failure");

        // 15. Externally changed theme on OFF must be protected by the
    }
}
