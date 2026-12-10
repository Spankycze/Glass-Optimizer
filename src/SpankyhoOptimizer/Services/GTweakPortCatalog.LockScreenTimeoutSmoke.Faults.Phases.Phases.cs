using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunLockFaultCasesPartAAsyncPhase(LockScreenTimeoutSmokeState state)
    {
        state.Current = 1; state.BackedUp = false; state.Original = null;
        state.Threw = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture,
                _ =>
                {
                    state.Current = 2;
                    throw new InvalidDataException("simulated registry kind mismatch");
                }, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { state.Threw = true; }
        LockScreenTimeoutSmokeCheck(state.Threw && state.Current == 1, "readback mismatch rollback");

        // 12: Failed mutation + missing rollback are reported together.
        bool compound = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture,
                _ => throw new IOException("mutation error"),
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is InvalidOperationException;
        }
        LockScreenTimeoutSmokeCheck(compound, "missing rollback compound error");

        // 13: Failed mutation + thrown rollback preserve both causes.
        compound = false;
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("verify fault"),
                _ => Task.FromException<bool>(
                    new UnauthorizedAccessException("rollback rejected")),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is InvalidDataException &&
                       ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        LockScreenTimeoutSmokeCheck(compound, "thrown rollback compound error");

        // 14: OFF must respect an external edit instead of overwriting it.
    }
}
