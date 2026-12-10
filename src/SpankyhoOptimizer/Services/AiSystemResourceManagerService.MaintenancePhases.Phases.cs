using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private async Task<int> InspectLivePhaseAsyncPhase(AiSystemRuntimeItemState state, bool stopUnsafeTrials, DateTime nowUtc, CancellationToken token)
    {
        if (state.Kind.Equals("task", StringComparison.OrdinalIgnoreCase) &&
            AiManagedTaskHoldPolicy.ReleaseReason(state, nowUtc) is string dueReason)
        {
            // Even when the task has no new COM NextRunTime while
            // disabled, its saved pre-disable deadline is authoritative.
            // This is an AI-owned planned release, not a failed trial.
            RestoreManagedTaskForSchedule(state, dueReason, nowUtc, token);
            _quietLoadSamples.Clear();
            return 2;
        }

        if (AiMaintenanceTrialTimePolicy.InvalidPhaseReason(
                state.VerificationStartedUtc, state.VerificationLastSampleUtc,
                nowUtc, state.VerificationSamples) is string phaseTimeReason)
        {
            await RestoreMaintenanceTrialAsync(
                state, "A/B/A time evidence invalid: " + phaseTimeReason,
                token).ConfigureAwait(false);
            _quietLoadSamples.Clear();
            return 2;
        }

        // An active game or genuine CPU/RAM pressure must not leave a
        // service/task candidate in its experimental state for 30 minutes.
        if (stopUnsafeTrials)
        {
            await RestoreMaintenanceTrialAsync(state,
                "A/B/A stopped: unsafe or missing CPU/RAM evidence", token).ConfigureAwait(false);
            _quietLoadSamples.Clear();
            return 2;
        }
        return 0;
    }
}
