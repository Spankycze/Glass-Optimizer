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
    private static bool IsAdvancedPowerSetting(string id) => id is
        "core-park" or "idle-promote" or "idle-demote" or "boost-aggressive" or "epp-zero";

    private static bool IsAdaptiveDetailPowerSetting(string id) => id is
        "cppc-autonomous" or "perf-inc-policy" or "perf-dec-policy" or "perf-inc-threshold" or "perf-dec-threshold" or "perf-check" or
        "core-park-min" or "core-park-max" or "core-park-inc-policy" or "core-park-dec-policy" or "core-park-inc-time" or "core-park-dec-time" or
        "latency-unpark" or "latency-epp" or "latency-perf" or "duty-cycling" or "cpu-idle" or "wake-timers" or "hybrid-sleep" or "away-mode" or
        "video-bias" or "video-mode";

    private static (bool ActiveOk, int Drift, int Total) EvaluateCriticalPowerState(PowerPlanSnapshot snapshot)
    {
        bool activeOk = !string.IsNullOrWhiteSpace(snapshot.SpankyPlanGuid) &&
            string.Equals(snapshot.ActiveGuid, snapshot.SpankyPlanGuid, StringComparison.OrdinalIgnoreCase);
        var critical = snapshot.Settings
            .Where(x => !IsAdvancedPowerSetting(x.Id) && !IsAdaptiveDetailPowerSetting(x.Id) && x.CurrentValue is not null)
            .ToArray();
        return (activeOk, critical.Count(x => !x.IsApplied), critical.Length);
    }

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
    private UIElement PowerPlanSummary(PowerPlanSnapshot snapshot, UIElement actions)
    {
        var adaptiveProfile = PerformanceProfilesService.GetAdaptivePowerProfile();
        var recommended = snapshot.Settings
            .Where(x => !IsAdvancedPowerSetting(x.Id) && x.CurrentValue is not null)
            .ToArray();

        int active = recommended.Count(x => x.IsApplied);
        int drift = recommended.Count(x => !x.IsApplied);
        int total = recommended.Length;
        bool spankyActive = !string.IsNullOrWhiteSpace(snapshot.SpankyPlanGuid) &&
            string.Equals(snapshot.ActiveGuid, snapshot.SpankyPlanGuid, StringComparison.OrdinalIgnoreCase);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new Border
        {
            Padding = new Thickness(13, 10, 13, 10),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = spankyActive ? GlassBorderStrongBrush() : SectionBorderBrush(),
            Background = spankyActive ? GlassHeroSurfaceBrush() : GlassSurfaceLowBrush(),
            Child = new TextBlock
            {
                Text = spankyActive ? "Spankyho Performance — AKTIVNÍ" : $"Aktivní plán: {snapshot.ActivePlan}",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = spankyActive ? TextPrimaryBrush() : WarningBrush(),
                TextWrapping = TextWrapping.Wrap
            }
        });
        root.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric(
                "Active",
                spankyActive ? "Gaming" : snapshot.ActivePlan,
                spankyActive ? "Spankyho Performance je aktivní" : "Aktivní je jiný plán",
                spankyActive ? "SpankySuccessBrush" : "SpankyWarningBrush"),
            BuildDashboardMetric(
                "Recommended",
                $"{active}/{Math.Max(1, total)}",
                total > 0 ? $"{Math.Round(active * 100d / total):0}% odpovídá profilu" : "Žádné dostupné hodnoty",
                drift == 0 ? "SpankySuccessBrush" : "SpankyWarningBrush"),
            BuildDashboardMetric(
                "Drift",
                drift.ToString(),
                drift == 0 ? "Bez odchylek" : "Hodnot k opravě",
                drift == 0 ? "SpankySuccessBrush" : "SpankyWarningBrush"),
            BuildDashboardMetric(
                "CPU profil",
                $"EPP {adaptiveProfile.Epp}",
                $"{adaptiveProfile.Architecture} • parking min {adaptiveProfile.CoreMin}%")));

        AdaptivePowerRuntimeStatus? runtime = AdaptivePowerRuntimeService.ReadStatus();
        if (runtime != null && DateTime.UtcNow - runtime.UpdatedUtc < TimeSpan.FromSeconds(20))
        {
            string temp = runtime.TemperatureC is double c ? $"{c:0.0} °C" : "— °C";
            string power = runtime.PackagePowerW is double w ? $"{w:0.0} W" : "— W";
            string clock = runtime.ClockMHz is double mhz ? $"{mhz:0} MHz" : "— MHz";
            string blocker = string.IsNullOrWhiteSpace(runtime.Blocker) ? "none" : runtime.Blocker;

            root.Children.Add(new Border
            {
                Padding = new Thickness(11, 8, 11, 8),
                CornerRadius = new CornerRadius(9),
                Background = _darkTheme ? GlassSurfaceLowBrush() : SurfaceAltBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = runtime.GameActive
                        ? $"Adaptive runtime: PERFORMANCE • Diablo Immortal lock • load {runtime.LoadPercent:0.0}% • EPP {runtime.Epp} • boost {runtime.Boost} • {temp} • {clock} • {power}"
                        : $"Adaptive runtime: {runtime.Mode} • load {runtime.LoadPercent:0.0}% • EPP {runtime.Epp} • boost {runtime.Boost} • {temp} • {clock} • {power} • idle blocker: {blocker}",
                    FontSize = 10.5,
                    Foreground = TextSecondaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        var progressRow = new Grid { ColumnSpacing = 12 };
        progressRow.ColumnDefinitions.Add(new ColumnDefinition());
        progressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        progressRow.Children.Add(PowerProgressBar(active, Math.Max(1, total)));
        var pct = new TextBlock
        {
            Text = total > 0 ? $"{Math.Round(active * 100d / total):0}%" : "0%",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pct, 1);
        progressRow.Children.Add(pct);
        root.Children.Add(progressRow);

        var guardStatus = new TextBlock
        {
            Text = "Auto-ověření: kontroluji aktivní plán a ochranu po startu/přihlášení…",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(guardStatus);
        ScheduleAutomaticPowerGuardVerification(snapshot, guardStatus, _navigationGeneration);

        root.Children.Add(actions);

        return BuildDashboardCard(root, new Thickness(14, 12, 14, 12));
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
