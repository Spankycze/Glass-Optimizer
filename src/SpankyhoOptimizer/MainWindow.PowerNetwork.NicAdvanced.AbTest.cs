using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task NicRunAbTestAsync(NicAdvancedCardState state)
    {
        if (state.Busy || !state.HasAdapterIdentity || !state.CurrentState.HasValue) return;
        bool original = state.CurrentState.Value;
        string originalValue = state.Current;
        var mutation = new NicAbMutationGuard();
        PerformanceProfilesService.NicWorkflowLease? workflow = null;
        state.Busy = true;
        NicUpdateActionAvailability(state);
        try
        {
            bool handled;
            (handled, workflow, originalValue, original) = await NicAbTestFlowPhaseAsync(state, mutation, originalValue, original);
            if (handled) return;
        }
        catch (Exception ex)
        {
            if (workflow == null)
            {
                NicSetToggleState(state, null);
                state.Detail.Text = "A/B test se nepodařilo zahájit: " + ex.Message;
                ShowActionFeedback(state.Title + " A/B", ActionFeedbackKind.Failed, state.Detail.Text);
                return;
            }
            Exception? rollbackError = null;
            if (mutation.MayHaveChanged)
            {
                try
                {
                    await mutation.RestoreAsync(async () =>
                        { await workflow!.SetValueAsync(state.Aliases, originalValue, state.CardAdapterName); });
                }
                catch (Exception restoreEx)
                {
                    rollbackError = restoreEx;
                    LogService.Error("network", "NIC A/B rollback failed: " + state.Title, restoreEx);
                }
            }

            PerformanceProfilesService.InvalidateNicCache();
            NetworkDiagnosticsService.Invalidate();
            string readbackResult;
            try
            {
                var verifiedCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                string verifiedValue = ReadNicCapabilityForAdapter(verifiedCaps, state.Title, state.CardAdapterName);
                bool verifiedOn = NicCapabilityIsOn(verifiedValue)
                    ?? throw new InvalidOperationException("Stav ovladače nelze ověřit.");
                state.Current = verifiedValue;
                NicSetToggleState(state, verifiedOn);
                if (string.Equals(verifiedValue, originalValue, StringComparison.OrdinalIgnoreCase))
                {
                    mutation.ConfirmReadback(verifiedOn, original, restoredOriginal: true);
                    readbackResult = "Původní stav ověřen.";
                }
                else
                    readbackResult = "VAROVÁNÍ: původní stav síťové karty nebyl obnoven.";
            }
            catch (Exception readbackEx)
            {
                LogService.Error("network", "NIC A/B recovery read-back failed: " + state.Title, readbackEx);
                NicSetToggleState(state, null);
                readbackResult = "VAROVÁNÍ: stav síťové karty nelze ověřit.";
            }
            if (rollbackError != null)
                readbackResult += " Obnovení ovladače selhalo: " + rollbackError.Message;
            state.Detail.Text = "A/B test selhal: " + ex.Message + " " + readbackResult;
            ShowActionFeedback(state.Title + " A/B", ActionFeedbackKind.Failed, state.Detail.Text);
        }
        finally
        {
            workflow?.Dispose();
            state.Busy = false;
            NicUpdateActionAvailability(state);
        }
    }
}

