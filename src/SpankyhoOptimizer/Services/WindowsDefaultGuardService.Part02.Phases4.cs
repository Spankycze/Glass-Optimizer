using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    public static async Task RunAsyncPhase(CancellationToken cancellationToken)
    {
        try
        {
            // Off the UI startup path; no worker/process is created when all groups are off.
            await Task.Delay(TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                if (cancellationToken.IsCancellationRequested) break;
                try
                {
                    // No Task allocation or registry/NIC work when every consent is off.
                    // Any later approval is picked up on the next five-minute tick.
                    var approved = ReadApprovals();
                    if (approved.Count > 0)
                        await Task.Run(() => RepairScopedOnce(approved,
                            RepairInvocation.PeriodicGuard, cancellationToken), cancellationToken)
                            .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    // A transient scan/provider failure must not permanently stop
                    // monitoring. Retry at the normal 5-minute interval, not in a loop.
                    LogService.Error("default-guard", "Scan deferred until next cycle", ex);
                }
            } while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { LogService.Error("default-guard", "Windows default monitoring stopped", ex); }
    }
}

