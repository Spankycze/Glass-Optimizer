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
    private async Task RecoverInterruptedMaintenanceTrialsAsync(CancellationToken token)
    {
        IReadOnlyList<AiSystemRuntimeItemState> interrupted =
            AiPendingTrialSelectionPolicy.SnapshotInterruptedJournal(_items.Values);
        for (int index = 0; index < interrupted.Count; index++)
        {
            AiSystemRuntimeItemState state = interrupted[index];
            token.ThrowIfCancellationRequested();
            try
            {
                await RecoverSingleInterruptedItemAsync(state, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _lastError = "AI restart recovery: " + ex.GetBaseException().Message;
                LogService.Error("ai-system",
                    "AI restart recovery failed; retry on next maintenance tick", ex);
            }
        }
        _quietLoadSamples.Clear();
    }


}
