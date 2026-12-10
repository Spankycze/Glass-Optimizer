using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CursorRefreshDetectedPackAsyncPhase(CursorPageState state)
    {
            try
            {
                var detected = await Task.Run(() =>
                {
                    CursorCommunityPackService.SyncDetectedActivePackMetadata();
                    string? id = CursorCommunityPackService.CurrentCommunityPackId;
                    return CursorCommunityPackService.LoadBundledPacks()
                        .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                }).ConfigureAwait(false);

                if (state.Generation != _navigationGeneration || _section != "cursor") return;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (state.Generation != _navigationGeneration || _section != "cursor" || state.ActivePackText.Parent == null) return;
                    if (detected != null)
                        CursorShowActivePack(state, detected);
                    else
                    {
                        state.ActivePackText.Text = "Žádný cursor pack není aktuálně označený jako aktivní.";
                        state.ActivePreviewRow.Children.Clear();
                    }
                });
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", "Deferred cursor readback failed", ex);
                if (state.Generation != _navigationGeneration || _section != "cursor") return;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (state.Generation != _navigationGeneration || _section != "cursor" || state.ActivePackText.Parent == null) return;
                    state.ActivePackText.Text = "Aktivní cursor pack se nepodařilo ověřit: " + ex.Message;
                    state.ActivePackText.Foreground = WarningBrush();
                    ShowActionFeedback("Kurzory", ActionFeedbackKind.Failed, ex.Message);
                });
            }
    }
}

