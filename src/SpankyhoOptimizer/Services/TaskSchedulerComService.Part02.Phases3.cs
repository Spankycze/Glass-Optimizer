using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    internal static bool RunTaskRollbackOwnership188SmokePhase()
    {
        bool current = false;
        int reads = 0, writes = 0;
        bool Restore(bool confirmedWrite, bool original, bool requested)
        {
            return TryRestoreTaskStateAfterFailure(
                confirmedWrite, original, requested,
                () => { reads++; return current; },
                restored => { writes++; current = restored; });
        }
        // Setter threw; another task owner set the same target value.
        if (Restore(false, true, false) || reads != 0 || writes != 0)
            return false;
        // Setter succeeded, but another actor changed task state later.
        current = true;
        if (Restore(true, true, false) || reads != 1 || writes != 0)
            return false;
        // Only a confirmed own write still at our desired state can be
        // rolled back to the original after downstream failure.
        current = false;
        if (!Restore(true, true, false) || !current ||
            reads != 2 || writes != 1)
            return false;
        // A failed readback must not trigger a blind restoration write.
        int attemptedRestore = 0;
        if (TryRestoreTaskStateAfterFailure(
                true, true, false,
                () => throw new InvalidOperationException("synthetic COM read failure"),
                _ => attemptedRestore++) || attemptedRestore != 0)
            return false;
        return true;
    }
}

