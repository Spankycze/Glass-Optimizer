using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private StackPanel BuildAiRuntimeMasterPhase(StackPanel host, FanProfile profile, AiSystemRuntimeConfig systemConfig, AdaptivePowerRuntimeStatus? powerStatus)
    {
        var runtimePanel = new StackPanel { Spacing = 10 };
        var master = new ToggleSwitch
        {
            Header = "Automatická správa AI",
            OnContent = "AUTO",
            OffContent = "OFF",
            IsOn = profile.AiSmartRuntimeEnabled && systemConfig.Enabled
        };
        NormalizeToggleAppearance(master);
        master.Toggled += (_, _) => SafeTaskService.Forget(
            SaveAiMasterToggleVerifiedAsync(master), "ai-runtime", "Save AI master");
        host.Children.Add(new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 10, 0, 10),
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    master,
                    new TextBlock
                    {
                        Text = "Jeden přepínač AI řízení. Nastavení jednotlivých funkcí zůstane uložené.",
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = TextSecondaryBrush()
                    }
                }
            }
        });
        runtimePanel.Children.Add(new TextBlock
        {
            Text = AiActivePowerRuntimeSummaryPolicy.Describe(
                powerStatus, systemConfig.Enabled,
                systemConfig.PowerPlanEnabled, DateTime.UtcNow),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        });
        return runtimePanel;
    }

    private void BuildAiRuntimeDecisionPhase(StackPanel runtimePanel, StackPanel host, AiSystemRuntimeConfig systemConfig, AiSystemRuntimeHealth? systemHealth, bool systemFresh)
    {
        // Honest decisions, not a claimed live AI action: the GUI only has
        // the latest persisted Agent health snapshot. A stale report is
        // explicitly unknown, and an active game prevents new experiments.
        string decisionSummary = !systemConfig.Enabled
            ? "Vypnuto • automatické zásahy zastavené"
            : !systemFresh
                ? "Čekám na aktuální údaje RuntimeHostu • žádné domnělé úspory"
                : systemHealth!.LastGameActive
                    ? "Hraní • chráním hru a odkládám nové experimenty"
                    : !systemHealth.LastRealIdle
                        ? "Práce na PC • sleduji stav, nové experimenty odkládám"
                        : "Klidový režim • případné změny vyžadují platné měření A/B/A";
        runtimePanel.Children.Add(new TextBlock
        {
            Text = "Rozhodnutí AI (poslední vzorek): " + decisionSummary,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        });
        if (systemFresh && !string.IsNullOrWhiteSpace(systemHealth!.LastAction) &&
            !string.Equals(systemHealth.LastAction, "none", StringComparison.OrdinalIgnoreCase))
            runtimePanel.Children.Add(new TextBlock
            {
                Text = "Poslední akce: " + systemHealth.LastAction,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = TextSecondaryBrush()
            });

        // Only current, timestamped A/B/A evidence is credited. A historical
        // trial is a single observation, never accumulated whole-PC savings.
        if (systemFresh && systemHealth!.RecentVerifiedWins > 0 &&
            systemHealth.LatestVerifiedAtUtc is DateTime verifiedUtc &&
            verifiedUtc.Kind == DateTimeKind.Utc &&
            verifiedUtc <= DateTime.UtcNow &&
            DateTime.UtcNow - verifiedUtc <= TimeSpan.FromDays(7) &&
            double.IsFinite(systemHealth.LatestMeasuredCpuBenefitPp) &&
            systemHealth.LatestMeasuredCpuBenefitPp > 0)
        {
            string ramBenefit = systemHealth.LatestMeasuredAvailableRamBenefitMiB is double ramMiB &&
                double.IsFinite(ramMiB) && ramMiB >= AiPassiveMemoryTrialPolicy.MinimumObservedDifferenceMiB
                ? $" • RAM: +{ramMiB:0.#} MiB (ověřené pozorování)" : "";
            runtimePanel.Children.Add(new TextBlock
            {
                Text = $"Ověřený přínos AI: {systemHealth.LatestVerifiedTarget}" +
                       $" • CPU -{systemHealth.LatestMeasuredCpuBenefitPp:0.###} procentního bodu" +
                       ramBenefit + $" • {verifiedUtc.ToLocalTime():g}" +
                       " (jeden ověřený A/B/A pokus, ne trvalá úspora ani součet výkonu PC).",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = TextSecondaryBrush()
            });
        }

        // Power/verified-benefit evidence belongs with the status area,
        // not inside another visually nested section.
        host.Children.Add(runtimePanel);
    }
}

