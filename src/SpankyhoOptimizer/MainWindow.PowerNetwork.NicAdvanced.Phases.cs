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

    private sealed class NicAdvancedCardState
    {
        internal required string Title { get; init; }
        internal required string Description { get; init; }
        internal required string[] Aliases { get; init; }
        internal required string CardAdapterName { get; init; }
        internal required bool HasAdapterIdentity { get; init; }
        internal string Current { get; set; } = string.Empty;
        internal string Recommendation { get; set; } = string.Empty;
        internal bool Busy { get; set; }
        internal bool? CurrentState { get; set; }
        internal Grid Row { get; set; } = null!;
        internal TextBlock Detail { get; set; } = null!;
        internal TextBlock StateText { get; set; } = null!;
        internal Border SwitchTrack { get; set; } = null!;
        internal Border SwitchKnob { get; set; } = null!;
        internal Button SwitchButton { get; set; } = null!;
        internal Button? AbTestButton { get; set; }
        internal StackPanel? RightActions { get; set; }
    }

    private void BuildNicAdvancedCardShell(NicAdvancedCardState state, bool? recommendedOn, bool allowAbTest)
    {
        state.Row = new Grid { ColumnSpacing = 12 };
        state.Row.ColumnDefinitions.Add(new ColumnDefinition());
        state.Row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var textStack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock { Text = state.Title, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush() });
        state.Recommendation = recommendedOn.HasValue
            ? $"Recommended: {(recommendedOn.Value ? "ON" : "OFF")}."
            : allowAbTest ? "Doporučené: TEST / A/B." : "Recommended: driver default.";
        state.Detail = new TextBlock
        {
            Text = $"Aktuální: {state.Current} • {state.Recommendation} Důvod: {state.Description}",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        textStack.Children.Add(state.Detail);
        state.Row.Children.Add(textStack);

        state.StateText = new TextBlock
        {
            Text = state.CurrentState.HasValue ? (state.CurrentState.Value ? "ON" : "OFF") : "Neznámý",
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            Foreground = state.CurrentState == true ? SuccessBrush() : TextSecondaryBrush()
        };
        state.SwitchTrack = new Border
        {
            Width = 44,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = state.CurrentState == true ? UnifiedToggleOnTrack() : UnifiedToggleOffTrack(),
            BorderBrush = state.CurrentState == true
                ? ThemeColor(158, 116, 207, 250)
                : ThemeColor(96, 130, 171, 209),
            BorderThickness = new Thickness(1)
        };
        state.SwitchKnob = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = ThemeColor(252, 252, 255),
            HorizontalAlignment = state.CurrentState == true ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(1)
        };
        var switchVisual = new Grid { Width = 44, Height = 22 };
        switchVisual.Children.Add(state.SwitchTrack);
        switchVisual.Children.Add(state.SwitchKnob);
        state.SwitchButton = new Button
        {
            Content = switchVisual,
            Padding = new Thickness(0),
            MinWidth = 44,
            MinHeight = 22,
            Width = 44,
            Height = 22,
            Background = null,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        // This Button is a transparent HIT TARGET around a custom 44x22 switch,
        // not an action button. Prevent global blue Button visual-state resources
        // from covering the glass track during hover/press.
        foreach (string visualState in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            state.SwitchButton.Resources["ButtonBackground" + visualState] = ThemeColor(0, 0, 0, 0);
            state.SwitchButton.Resources["ButtonBorderBrush" + visualState] = ThemeColor(0, 0, 0, 0);
        }
        ToolTipService.SetToolTip(state.SwitchButton, state.Title);
        EnsureAccessibleButton(state.SwitchButton, state.Title);
    }

    private void NicUpdateActionAvailability(NicAdvancedCardState state)
    {
        state.SwitchButton.IsEnabled = !state.Busy && state.HasAdapterIdentity && state.CurrentState.HasValue;
        if (state.AbTestButton != null) state.AbTestButton.IsEnabled = !state.Busy && state.HasAdapterIdentity && state.CurrentState.HasValue;
    }

    private void NicSetToggleState(NicAdvancedCardState state, bool? value)
    {
        state.CurrentState = value;
        state.SwitchTrack.Background = value == true ? UnifiedToggleOnTrack() : UnifiedToggleOffTrack();
        state.SwitchTrack.BorderBrush = value == true
            ? ThemeColor(158, 116, 207, 250)
            : ThemeColor(96, 130, 171, 209);
        state.SwitchKnob.HorizontalAlignment = !value.HasValue ? HorizontalAlignment.Center
            : value.Value ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        state.StateText.Text = value.HasValue ? (value.Value ? "ON" : "OFF") : "Neznámý";
        state.StateText.Foreground = value == true ? SuccessBrush() : TextSecondaryBrush();
        NicUpdateActionAvailability(state);
    }

    private async Task NicApplyToggleAsync(NicAdvancedCardState state, bool requested)
    {
        PerformanceProfilesService.NicWorkflowLease? workflow = null;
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

