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

    private void BuildAiRuntimePanel(StackPanel host, FanProfile profile, AiSystemRuntimeConfig systemConfig, AiSystemRuntimeHealth? systemHealth, AdaptivePowerRuntimeStatus? powerStatus, bool systemFresh)
    {
        var runtimePanel = BuildAiRuntimeMasterPhase(host, profile, systemConfig, powerStatus);
        BuildAiRuntimeDecisionPhase(runtimePanel, host, systemConfig, systemHealth, systemFresh);
    }

    private (StackPanel Scope, FrameworkElement MaintenanceCard, Grid ActionsHost) BuildAiRuntimeScopeSection(int generation, CancellationToken token, AiSystemRuntimeConfig systemConfig)
    {
        var scope = new StackPanel { Spacing = 8 };
        scope.Children.Add(BuildRuntimeToggleRow(
            "Power Plan",
            "Plán napájení podle aktuální zátěže; po vypnutí obnova původního stavu.",
            systemConfig.PowerPlanEnabled,
            enabled => SaveAiScopeAsync(c => c with { PowerPlanEnabled = enabled }, enabled)));
        scope.Children.Add(QuickButton("Otevřít síť", () => ShowSectionAsync("network")));
        scope.Children.Add(new TextBlock
        {
            Text = "System/UI/Explorer/Security tweaky zůstávají ruční. AI je automaticky nemění.",
            FontSize = 12,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        scope.Children.Add(BuildRuntimeToggleRow(
            "Služby",
            "Jen povolené volitelné služby Windows při delší nečinnosti. AI ověřuje přínos a původní stav umí obnovit.",
            systemConfig.ServicesEnabled,
            enabled => SaveAiRuntimeConfigVerified(
                c => c with { ServicesEnabled = enabled }, c => c.ServicesEnabled, enabled, restartAgent: true)));
        scope.Children.Add(BuildRuntimeToggleRow(
            "Plánované úlohy",
            "Jen bezpečně vybrané úlohy Windows. Zásah až po ověření nečinnosti; při návratu používání obnova.",
            systemConfig.ScheduledTasksEnabled,
            enabled => SaveAiRuntimeConfigVerified(
                c => c with { ScheduledTasksEnabled = enabled }, c => c.ScheduledTasksEnabled, enabled, restartAgent: true)));
        scope.Children.Add(BuildRuntimeToggleRow(
            "Ovladače / zařízení",
            "Jen volitelné neaktivní ovladače; změny případně až po restartu Windows.",
            systemConfig.OptionalDevicesEnabled,
            enabled => SaveAiRuntimeConfigVerified(
                c => c with { OptionalDevicesEnabled = enabled }, c => c.OptionalDevicesEnabled, enabled, restartAgent: true)));

        var maintenanceCard = BuildAiRuntimeFlatCard(
            "Správa Windows",
            "Všechny funkce mají vlastní AUTO/OFF a bezpečné vrácení změn.",
            scope,
            expanded: true);

        var actionsHost = new Grid();
        actionsHost.Children.Add(new TextBlock
        {
            Text = "Načítám AI Actions…",
            FontSize = 12,
            Foreground = TextSecondaryBrush(),
            Margin = new Thickness(2, 4, 2, 4)
        });
        SafeTaskService.Forget(
            LoadAiRuntimeActionsDeferredAsync(actionsHost, generation, token),
            "ai-runtime",
            "Deferred AI actions render");
        return (scope, maintenanceCard, actionsHost);
    }

    private (FrameworkElement SelfCard, FrameworkElement SafetyCard) BuildAiRuntimeSelfSafety(int generation, CancellationToken token, AiSystemRuntimeConfig systemConfig)
    {
        var self = new StackPanel { Spacing = 8 };
        self.Children.Add(BuildRuntimeToggleRow(
            "Self-optimalizace Optimizeru",
            "Automaticky omezuje vlastní zbytečnou práci na pozadí. Ostatní aplikace ani tvoje RAM nemění.",
            systemConfig.SelfOptimizationEnabled,
            enabled => SaveAiRuntimeConfigVerified(
                c => c with { SelfOptimizationEnabled = enabled }, c => c.SelfOptimizationEnabled, enabled)));
        var selfCard = BuildAiRuntimeFlatCard(
            "Výkon Optimizeru",
            "Sleduje a šetří prostředky pouze vlastní aplikace",
            self,
            expanded: true);

        // The self-optimization card is already materialized locally;
        // build the adjacent safety card without another dispatcher round trip.
        ThrowIfNavigationStale(generation, token);
        var safety = new StackPanel { Spacing = 8 };
        safety.Children.Add(new TextBlock
        {
            Text = "Povolené změny se ověřují a lze je vrátit. Kritické součásti Windows jsou chráněné.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        });
        safety.Children.Add(QuickButton("Zrušit naučené blokace", async () =>
        {
            // Removing learned protection allows previously failed candidates
            // into future trials. It must be an explicit confirmed action.
            var explanation = new TextBlock
            {
                Text = "Dříve neúspěšné volitelné optimalizace se mohou znovu vyhodnocovat. " +
                       "Aktuální nastavení Windows se tímto krokem nemění.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = TextPrimaryBrush()
            };
            if (!await ShowStyledContentAsync("Ochrana AI",
                    "Opravdu chceš povolit nové pokusy u dříve zablokovaných položek?",
                    explanation, "Zrušit blokace"))
                return;
            try
            {
                int changed = await Task.Run(
                    AiSystemResourceManagerService.ResetLearnedProtection,
                    _windowLifetimeCts.Token);
                if (_section == "ai-runtime")
                    await RefreshAiRuntimePageAsync();
                await ShowMessageAsync("Ochrana AI",
                    changed == 0 ? "Žádné naučené blokace nebyly změněny." :
                    $"Naučené blokace byly zrušeny u {changed} položek.");
            }
            catch (OperationCanceledException) when (_windowLifetimeCts.IsCancellationRequested) { }
            catch (Exception ex)
            {
                LogService.Error("ai-runtime", "Learned protection reset failed", ex);
                if (!_windowLifetimeCts.IsCancellationRequested)
                    await ShowMessageAsync("Ochrana AI",
                        "Naučené blokace se nepodařilo bezpečně změnit. " + ex.Message);
            }
        }));
        var safetyCard = BuildAiRuntimeFlatCard(
            "Ochrana a obnova",
            "Bez zásahů do kritických služeb, sítě, úložiště nebo startu systému",
            safety,
            expanded: true);
        return (selfCard, safetyCard);
    }

    private async Task BuildAiRuntimeGuardRepairAsync(int generation, CancellationToken token, StackPanel scope)
    {
        // One verified switch controls only the registry guard. Network/NIC
        // evidence is deliberately excluded from AI Runtime and from this toggle.
        try
        {
            var registrySnapshot = await Task.Run(() =>
            {
                var values = WindowsDefaultGuardService.ScanReadOnly(token,
                    includeNetworkObservation: false);
                token.ThrowIfCancellationRequested();
                var approvedGroups = values.Where(value => value.Approved)
                    .Select(value => value.GroupId)
                    .Distinct(StringComparer.Ordinal).Count();
                var health = WindowsDefaultGuardService.DescribeAiWindowsRegistryHealth(
                    values, WindowsDefaultGuardService.CanRepairMachineRegistry())
                    .Split('\n')[0].Trim();
                return (Health: health, ApprovedGroups: approvedGroups);
            }, token);
            ThrowIfNavigationStale(generation, token);
            scope.Children.Add(BuildRuntimeToggleRow(
                "Hlídání registrů Windows",
                registrySnapshot.Health + " • 11 pravidel / 7 skupin. " +
                (registrySnapshot.ApprovedGroups is > 0 and < 7
                    ? $"Dříve zapnuto {registrySnapshot.ApprovedGroups}/7; přepínač sjednotí nastavení. "
                    : "") +
                "Kontrola každých 5 minut při běžícím Optimizeru. HKLM vyžaduje správce.",
                registrySnapshot.ApprovedGroups == 7,
                async enabled =>
                {
                    await Task.Run(() =>
                    {
                        WindowsDefaultGuardService.SetRegistryGuardEnabled(enabled);
                        int count = WindowsDefaultGuardService.CountApprovedRegistryGroups();
                        if (count != (enabled ? 7 : 0))
                            throw new System.IO.IOException(
                                "Společné schválení hlídání registrů se nepodařilo ověřit.");
                    }, _windowLifetimeCts.Token);
                }));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Info("default-guard", "AI registry evidence unavailable: " + ex.GetType().Name);
        }
    }
}

