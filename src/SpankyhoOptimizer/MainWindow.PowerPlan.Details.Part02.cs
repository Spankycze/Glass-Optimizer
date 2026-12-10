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
    private UIElement BuildAdaptivePowerDetails(PowerSettingState[] settings)
    {
        var root = new StackPanel { Spacing = 8 };
        var detailsHost = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        var toggle = new Button
        {
            Content = $"Adaptive CPU V3 — rozšířené volby ({settings.Length})  ▾",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 9, 12, 9),
            CornerRadius = new CornerRadius(8),
            Background = SectionHeaderBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            Foreground = TextPrimaryBrush()
        };
        bool loaded = false;
        bool expanded = false;
        toggle.Click += (_, _) =>
        {
            expanded = !expanded;
            if (expanded && !loaded)
            {
                loaded = true;
                detailsHost.Children.Add(PowerSettingsGrid(settings));
            }
            detailsHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = $"Adaptive CPU V3 — rozšířené volby ({settings.Length})  {(expanded ? "▴" : "▾")}";
        };
        root.Children.Add(toggle);
        root.Children.Add(detailsHost);
        return new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 8, 0, 0),
            Child = root
        };
    }

    private void ScheduleAutomaticPowerGuardVerification(
        PowerPlanSnapshot snapshot,
        TextBlock statusText,
        int generation)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration || _section != "power" || statusText.Parent == null) return;
            SafeTaskService.Forget(
                VerifyAndRepairPowerGuardAsync(snapshot, statusText, generation),
                "power",
                "Automatic power plan guard verification");
        });
    }

    private async Task VerifyAndRepairPowerGuardAsync(
        PowerPlanSnapshot snapshot,
        TextBlock statusText,
        int generation)
    {
        string? targetGuid = snapshot.SpankyPlanGuid;
        if (string.IsNullOrWhiteSpace(targetGuid))
        {
            if (generation == _navigationGeneration && _section == "power" && statusText.Parent != null)
            {
                statusText.Text = "Auto-ověření: Spankyho Performance ještě není vytvořený.";
                statusText.Foreground = TextSecondaryBrush();
            }
            return;
        }

        try
        {
            var status = await PowerPlanGuardService.ReadStatusAsync(
                targetGuid, _windowLifetimeCts.Token);
            bool targetActive = string.Equals(
                snapshot.ActiveGuid, targetGuid, StringComparison.OrdinalIgnoreCase);
            bool guardArmed =
                string.Equals(status.ConfiguredGuid, targetGuid, StringComparison.OrdinalIgnoreCase) &&
                (status.LogonConfigured || status.BootConfigured);

            if (targetActive && (!status.LogonConfigured || !status.BootConfigured))
            {
                await PowerPlanGuardService.EnsureAsync(targetGuid, _windowLifetimeCts.Token);
                status = await PowerPlanGuardService.ReadStatusAsync(
                    targetGuid, _windowLifetimeCts.Token);
                LogService.Info("power",
                    $"POWER_AUTO_GUARD_REPAIRED active=true boot={status.BootConfigured} logon={status.LogonConfigured}");
            }
            else if (!targetActive && guardArmed)
            {
                await PowerPlanGuardService.EnsureAsync(targetGuid, _windowLifetimeCts.Token);
                long guardRunCursor = await PowerPlanGuardService.RunNowAsync(
                    targetGuid, _windowLifetimeCts.Token);
                await Task.Delay(1100, _windowLifetimeCts.Token);
                PowerPlanStateService.InvalidateCache();
                var repaired = await PowerPlanStateService.ReadAsync(
                    _windowLifetimeCts.Token, forceRefresh: true);
                targetActive = string.Equals(
                    repaired.ActiveGuid, targetGuid, StringComparison.OrdinalIgnoreCase);
                status = await PowerPlanGuardService.ReadStatusAsync(
                    targetGuid, _windowLifetimeCts.Token,
                    minimumStatusRecordOffset: guardRunCursor);

                LogService.Info("power",
                    $"POWER_AUTO_GUARD_RESTORE active={targetActive} boot={status.BootConfigured} logon={status.LogonConfigured}");

                if (targetActive && generation == _navigationGeneration && _section == "power")
                {
                    InvalidatePowerPageCache();
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (generation == _navigationGeneration && _section == "power")
                            SafeTaskService.Forget(
                                ShowSectionAsync("power"),
                                "power",
                                "Refresh auto-restored power plan");
                    });
                }
            }

            if (generation != _navigationGeneration || _section != "power" || statusText.Parent == null) return;

            string activeText = targetActive ? "plán aktivní" : "jiný plán aktivní";
            string bootText = status.BootConfigured ? "po startu OK" : "po startu chybí";
            string logonText = status.LogonConfigured ? "po přihlášení OK" : "po přihlášení chybí";
            string lastText = status.LastRunOk
                ? "poslední kontrola OK"
                : status.LastResult;

            statusText.Text =
                $"Auto-ověření: {activeText} • {bootText} • {logonText} • {lastText}";
            statusText.Foreground =
                targetActive && status.BootConfigured && status.LogonConfigured
                    ? SuccessBrush()
                    : WarningBrush();
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Automatic power guard verification failed", ex);
            if (_section == "power")
            {
                statusText.Text = "Auto-ověření Power Planu selhalo: " + ex.Message;
                statusText.Foreground = WarningBrush();
            }
        }
    }

    private UIElement PowerProgressBar(int value, int maximum)
    {
        int safeMax = Math.Max(1, maximum);
        int safeValue = Math.Clamp(value, 0, safeMax);
        var grid = new Grid { Height = 7, HorizontalAlignment = HorizontalAlignment.Stretch };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, safeValue), GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, safeMax - safeValue), GridUnitType.Star) });
        var track = new Border { Background = GlassTrackBrush(), CornerRadius = new CornerRadius(4) };
        Grid.SetColumnSpan(track, 2); grid.Children.Add(track);
        var fill = new Border { Background = ButtonVioletBrush(), CornerRadius = new CornerRadius(4) };
        Grid.SetColumn(fill, 0); grid.Children.Add(fill);
        return grid;
    }
}
