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


}
