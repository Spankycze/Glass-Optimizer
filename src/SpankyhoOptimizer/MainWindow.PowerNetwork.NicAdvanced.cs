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
    private void AddNicAdvancedCapabilityCard(StackPanel host, IReadOnlyDictionary<string, string> caps,
        string title, string description, string[] aliases, bool? recommendedOn = null, bool allowAbTest = false)
    {
        string current = CapabilityValue(caps, title);
        if (string.Equals(current, "Unsupported", StringComparison.OrdinalIgnoreCase))
        {
            LogService.Info("network", $"NIC capability hidden-unsupported={title}");
            return;
        }

        string cardAdapterName = caps.TryGetValue("Adapter", out string? adapterName)
            ? adapterName ?? string.Empty : string.Empty;
        bool hasAdapterIdentity = !string.IsNullOrWhiteSpace(cardAdapterName);
        bool? isOn = NicCapabilityIsOn(current);

        var state = new NicAdvancedCardState
        {
            Title = title,
            Description = description,
            Aliases = aliases,
            Current = current,
            CardAdapterName = cardAdapterName,
            HasAdapterIdentity = hasAdapterIdentity,
            CurrentState = isOn
        };
        BuildNicAdvancedCardShell(state, recommendedOn, allowAbTest);

        state.SwitchButton.Click += (_, _) =>
        {
            if (state.Busy || !state.HasAdapterIdentity || !state.CurrentState.HasValue) return;
            bool requested = !state.CurrentState.Value;
            state.Busy = true;
            NicSetToggleState(state, requested);
            SafeTaskService.Forget(NicApplyToggleAsync(state, requested), "network", "Advanced NIC toggle " + title);
        };

        var rightActions = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        state.RightActions = rightActions;
        rightActions.Children.Add(state.SwitchButton);
        rightActions.Children.Add(state.StateText);
        if (allowAbTest)
        {
            state.AbTestButton = QuickButton("A/B test", async () =>
            {
                if (state.Busy || !state.HasAdapterIdentity || !state.CurrentState.HasValue) return;
                await NicRunAbTestAsync(state);
            });
            rightActions.Children.Add(state.AbTestButton);
        }
        NicSetToggleState(state, isOn);

        Grid.SetColumn(rightActions, 1);
        state.Row.Children.Add(rightActions);

        host.Children.Add(new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = state.Row
        });
    }


    // NIC property mutations may succeed at driver level and then throw during
    // verification. Mark the attempt *before* awaiting, and retain that state
    // until the original setting has been confirmed by an independent read.
    private sealed class NicAbMutationGuard
    {
        internal bool MayHaveChanged { get; private set; }

        internal async Task ApplyTrialAsync(Func<Task> apply)
        {
            MayHaveChanged = true;
            await apply();
        }

        internal async Task RestoreAsync(Func<Task> restore)
        {
            if (MayHaveChanged)
                await restore();
        }

        internal void ConfirmReadback(bool actual, bool expected, bool restoredOriginal)
        {
            if (actual != expected)
                throw new InvalidOperationException(
                    "NIC A/B read-back did not confirm the expected driver setting.");
            if (restoredOriginal)
                MayHaveChanged = false;
        }
    }


}
