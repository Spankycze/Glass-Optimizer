using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    internal static async Task<int> EnsureGuardThenCleanupPerformanceDuplicatesAsyncPhase(Func<CancellationToken, Task<(bool Success, string Output)>> readActive, Func<DuplicatePowerPlanCleanupPlan, string, bool> tryRevalidateNative, Func<string, CancellationToken, Task<bool>> removeDuplicate, Action<string> reportFailure, Action onGuardCommitted, CancellationToken token, DuplicatePowerPlanCleanupPlan cleanupPlan)
    {
        onGuardCommitted();

        int removed = 0;
        foreach (string candidate in cleanupPlan.DeleteGuids)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // The core asks the power manager which scheme is active, so the
                // safety revalidation costs no process. The injected tool answer
                // stays for a core without the export.
                if (!tryRevalidateNative(cleanupPlan, candidate))
                {
                    (bool success, string output) = await readActive(token)
                        .ConfigureAwait(false);
                    EnsureDuplicatePowerPlanDeletionStillSafe(
                        cleanupPlan, candidate, success, output);
                }
                token.ThrowIfCancellationRequested();
                if (await removeDuplicate(candidate, token).ConfigureAwait(false))
                    removed++;
                else
                    reportFailure("Úklid duplicit neodstranil plán " + candidate);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw; // caller knows guard is already committed; no rollback
            }
            catch (Exception ex)
            {
                // Best effort AFTER persistence. A failed/changed active
                // read must stop all further deletes; it must not rollback
                // a successfully installed guard or active performance plan.
                reportFailure("Úklid duplicit byl bezpečně přerušen: " + ex.Message);
                break;
            }
        }
        return removed;
    }
}
