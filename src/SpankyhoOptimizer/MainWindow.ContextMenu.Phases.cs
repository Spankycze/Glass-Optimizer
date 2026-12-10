using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RefreshContextMenuUiStateAsyncPhase(ContextMenuUiState state, int generation, int refreshVersion)
    {
        try
        {
            ContextMenuStateSnapshot snapshot = await Task.Run(ReadContextMenuStateSnapshot).ConfigureAwait(false);
            bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (refreshVersion != System.Threading.Volatile.Read(ref _contextMenuRefreshVersion)) return;
                if (generation == _navigationGeneration && _section == "ui" && ReferenceEquals(_contextMenuUiCache, state))
                    ApplyContextMenuStateSnapshot(state, snapshot);
                else
                    state.Busy = false;
            });
            if (!queued && refreshVersion == System.Threading.Volatile.Read(ref _contextMenuRefreshVersion))
                state.Busy = false;
        }
        catch (Exception ex)
        {
            if (refreshVersion == System.Threading.Volatile.Read(ref _contextMenuRefreshVersion))
                state.Busy = false;
            LogService.Error("ui", "Context Menu state refresh failed", ex);
        }
    }
}
