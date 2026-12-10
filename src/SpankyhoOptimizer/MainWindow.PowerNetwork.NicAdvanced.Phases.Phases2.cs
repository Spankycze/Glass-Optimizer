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

    private async Task NicApplyToggleAsyncPhase(NicAdvancedCardState state, bool requested, PerformanceProfilesService.NicWorkflowLease? workflow)
    {
        try
        {
            state.SwitchButton.IsEnabled = false;
            state.Detail.Text = requested ? "Zapínám a ověřuji skutečný stav…" : "Vypínám a ověřuji skutečný stav…";
            LogService.Info("network", $"NIC_TOGGLE_CLICK name={state.Title} requested={requested}");
            workflow = await PerformanceProfilesService.BeginNicWorkflowAsync();
            string result = await workflow.SetToggleAsync(state.Aliases, requested, state.CardAdapterName);
            PerformanceProfilesService.InvalidateNicCache();

            var freshCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
            string freshValue = ReadNicCapabilityForAdapter(freshCaps, state.Title, state.CardAdapterName);
            bool? actual = NicCapabilityIsOn(freshValue);
            state.Current = freshValue;
            NicSetToggleState(state, actual);

            if (!actual.HasValue || actual.Value != requested)
                throw new InvalidOperationException($"{state.Title}: driver změnu nepotvrdil ({freshValue}).");

            state.Detail.Text = $"Aktuální: {freshValue} • {state.Recommendation} Důvod: {state.Description}";
            ShowActionFeedback(state.Title, ActionFeedbackKind.Verified, result + " • Ověřeno: " + freshValue);
            LogService.Info("network", $"NIC_TOGGLE_VERIFIED name={state.Title} requested={requested} actual={actual} value={freshValue}");
        }
        catch (Exception ex)
        {
            LogService.Error("network", $"Advanced NIC toggle failed: {state.Title}", ex);
            if (workflow == null)
            {
                // A failed waiter must not invalidate the active owner's snapshot.
                NicSetToggleState(state, null);
                state.Detail.Text = "Změnu síťové karty se nepodařilo zahájit: " + ex.Message;
                ShowActionFeedback(state.Title, ActionFeedbackKind.Failed, state.Detail.Text);
                return;
            }
            PerformanceProfilesService.InvalidateNicCache();
            try
            {
                var freshCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                string freshValue = ReadNicCapabilityForAdapter(freshCaps, state.Title, state.CardAdapterName);
                state.Current = freshValue;
                NicSetToggleState(state, NicCapabilityIsOn(freshValue));
                state.Detail.Text = $"Aktuální: {freshValue} • změna se nepodařila: {ex.Message}";
            }
            catch
            {
                NicSetToggleState(state, null);
                state.Detail.Text = "Stav síťové karty nelze ověřit. Změna se nepodařila: " + ex.Message;
            }
            ShowActionFeedback(state.Title, ActionFeedbackKind.Failed, ex.Message);
        }
        finally
        {
            workflow?.Dispose();
            state.Busy = false;
            NicUpdateActionAvailability(state);
        }
    }
}
