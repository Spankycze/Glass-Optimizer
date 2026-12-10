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

    private StackPanel PowerSettingHeaderPhase(PowerSettingState state)
    {
        var root = new StackPanel { Spacing = 8 };
        var top = new Grid { ColumnSpacing = 10 };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(new TextBlock
        {
            Text = state.Title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        var badge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 3, 7, 3),
            Background = state.IsApplied ? SuccessBrush() : WarningBrush(),
            VerticalAlignment = VerticalAlignment.Top
        };
        badge.Child = new TextBlock
        {
            Text = state.CurrentValue is null ? "NEDOSTUPNÉ" : state.IsApplied ? "AKTIVNÍ" : "NEAKTIVNÍ",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = OnAccentTextBrush()
        };
        Grid.SetColumn(badge, 1);
        top.Children.Add(badge);
        root.Children.Add(top);

        root.Children.Add(new TextBlock
        {
            Text = state.Description,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var current = PowerValueBlock("AKTUÁLNĚ", state.CurrentText);
        current.Width = 210;
        var target = PowerValueBlock("RECOMMENDED", state.RecommendedText);
        target.Width = 210;
        values.Children.Add(current);
        values.Children.Add(target);
        root.Children.Add(values);
        return root;
    }

    private Button PowerSettingApplyPhase(PowerSettingState state)
    {
        var apply = new Button
        {
            Content = state.IsApplied ? "Ověřeno" : "Nastavit cílovou hodnotu",
            IsEnabled = !state.IsApplied && state.CurrentValue is not null,
            Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(6),
            Background = state.IsApplied ? SurfaceBrush() : AccentBrush(),
            Foreground = TextPrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        ApplyMaterialButtonAppearance(apply, primary: !state.IsApplied);
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        apply.Click += (_, _) => SafeTaskService.Forget(
            ApplyPowerSettingAsync(), "power", "Apply setting " + state.Id);
        async Task ApplyPowerSettingAsync()
        {
            try
            {
                apply.IsEnabled = false;
                await WindowsActions.SetCurrentPowerOptionAsync(state.Subgroup, state.Setting, state.RecommendedValue);
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                var refreshed = await PowerPlanStateService.ReadAsync(forceRefresh: true);
                var verified = refreshed.Settings.FirstOrDefault(x => x.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase));
                if (verified?.IsApplied == true)
                    ShowActionFeedback(state.Title, ActionFeedbackKind.Verified, $"Read-back: {verified.CurrentText}.");
                else
                    ShowActionFeedback(state.Title, ActionFeedbackKind.Failed, "Read-back nepotvrdil cílovou hodnotu.");
                await ShowSectionAsync("power");
            }
            catch (Exception ex)
            {
                LogService.Error("Power setting apply failed: " + state.Id, ex);
                await ShowMessageAsync("Power Plan", ex.Message);
                apply.IsEnabled = true;
            }
        }
        return apply;
    }
}

