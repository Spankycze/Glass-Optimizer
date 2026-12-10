using System;
using System.Diagnostics;
using System.IO;

namespace SpankyhoOptimizer.Services;

public static partial class AiPerformanceExperimentCoordinator
{

    internal static string RunFunctionalSmokePhase2(long frequency, long first, long atLimit, string temp)
    {
        try
        {
            if (IsLeasedByOtherProcess(temp))
                throw new InvalidOperationException("Uncreated experiment lease appeared busy.");
            using (var owner = TryAcquireFileLease(temp) ??
                throw new InvalidOperationException("Cannot acquire synthetic AI lease."))
            {
                if (!HasLiveNativeLease(owner) ||
                    MayExpireLocalLease(true, !owner.SafeFileHandle.IsClosed,
                        IsMonotonicLeaseExpired(first, atLimit + 1, frequency)))
                    throw new InvalidOperationException(
                        "Expired synthetic trial disposed a live cross-process lease.");
                if (!IsLeasedByOtherProcess(temp))
                    throw new InvalidOperationException("Second runtime host did not observe the exclusive lease.");
                using var contender = TryAcquireFileLease(temp);
                if (contender != null)
                    throw new InvalidOperationException("Competing runtime host acquired active trial lease.");
                // Simulate a native file handle unexpectedly closed while
                // its owner label still exists; never authorize a new tick.
                owner.Dispose();
                if (HasLiveNativeLease(owner) ||
                    !MayExpireLocalLease(true, HasLiveNativeLease(owner), true))
                    throw new InvalidOperationException(
                        "Lost experiment handle was still treated as an active native lease.");
            }
            if (IsLeasedByOtherProcess(temp))
                throw new InvalidOperationException("Released experiment lease still appears busy.");
            using (var recovered = TryAcquireFileLease(temp))
            {
                if (recovered == null)
                    throw new InvalidOperationException("Experiment lock did not become reusable after release.");
            } // close last native file handle BEFORE trying to unlink
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
        if (File.Exists(temp))
            throw new InvalidOperationException("Experiment regression leaked its temporary lock file.");
        return "AI_EXPERIMENT_MONOTONIC_LEASE_SMOKE_OK wallClockJumpIgnored=true " +
               "threshold20min=true retainedWhileHeld=true crossHostExclusive=true " +
               "recoveredAfterRelease=true tempCleanup=true registryWrites=0";
    }
}
