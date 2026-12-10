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
    private async Task<bool> EvaluatePendingMaintenanceFeedbackAsync(
        bool comparableQuietSample,
        bool stopUnsafeTrials,
        double loadPercent,
        DateTime nowUtc,
        AiSystemSmoothnessHealth? agentSmoothness,
        CancellationToken token)
    {
        // A single stable ordered snapshot survives async phase changes
        // without LINQ's iterator, sorter and intermediate array allocations.
        IReadOnlyList<AiSystemRuntimeItemState> pending =
            AiPendingTrialSelectionPolicy.OrderedPendingTrials(_items.Values);

        if (pending.Count == 0)
            return false;

        for (int index = 0; index < pending.Count; index++)
        {
            int itemFlow = await EvaluatePendingItemAsync(pending[index], comparableQuietSample, stopUnsafeTrials, loadPercent, nowUtc, agentSmoothness, token).ConfigureAwait(false);
            if (itemFlow == 1) break;
            if (itemFlow == 2) continue;
        }

        return true;
    }


}
