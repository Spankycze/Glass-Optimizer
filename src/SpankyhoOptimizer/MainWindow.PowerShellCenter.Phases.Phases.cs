using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (Button Install, Button Restore, Button Auto, Button Source) BuildPowerShellCenterButtonsPhasePhase(CancellationToken token, int generation, PowerShellRefreshState refreshState)
    {
        var install = PrimaryQuickButton("INSTALOVAT / AKTUALIZOVAT", async () =>
        {
            if (!await ShowStyledConfirmAsync(
                "Titus PowerShell",
                "Stáhnout aktuální immutable commit z oficiálního repozitáře, ověřit setup.ps1 a spustit jeho instalaci? Existující profil se zálohuje jako oldprofile-*.ps1.",
                "Pokračovat", "Zrušit", "PowerShell"))
                return;

            var result = await RunCancellableWithProgressAsync(
                "Titus PowerShell",
                "Stahuji a instaluji profil z oficiálního GitHub repozitáře…",
                ct => ChrisTitusIntegrationService.InstallOrUpdatePowerShellProfileAsync(ct));
            if (!result.Completed) return;
            PowerShellRefreshStatuses(refreshState, token, generation);
            ShowActionFeedback("Titus PowerShell", ActionFeedbackKind.Verified, result.Result);
        });
        var restore = QuickButton("OBNOVIT ZÁLOHU", async () =>
        {
            var result = await RunCancellableWithProgressAsync(
                "Titus PowerShell",
                "Obnovuji poslední oldprofile zálohu…",
                ct => ChrisTitusIntegrationService.RestoreLatestPowerShellProfileBackupAsync(ct));
            if (!result.Completed) return;
            PowerShellRefreshStatuses(refreshState, token, generation);
            ShowActionFeedback("Titus PowerShell", ActionFeedbackKind.Verified, result.Result);
        });
        Button? auto = null;
        auto = QuickButton(ChrisTitusIntegrationService.GetProfileAutoUpdateEnabled()
            ? "AUTO UPDATE: ZAPNUTO" : "AUTO UPDATE: VYPNUTO", async () =>
        {
            bool enabled = ChrisTitusIntegrationService.GetProfileAutoUpdateEnabled();
            if (!enabled && !await ShowStyledConfirmAsync(
                "Automatické aktualizace Titus PowerShell",
                "Povolit při budoucím spuštění Optimizeru automatickou aktualizaci profilu z GitHubu? Před aktualizací se uloží stav profilu a při chybě se vrátí zpět. Vyžaduje správce.",
                "Zapnout", "Zrušit", "PowerShell")) return;
            ChrisTitusIntegrationService.SetProfileAutoUpdateEnabled(!enabled);
            if (auto != null) auto.Content = enabled ? "AUTO UPDATE: VYPNUTO" : "AUTO UPDATE: ZAPNUTO";
            PowerShellRefreshStatuses(refreshState, token, generation);
        });
        var source = QuickButton("GITHUB", async () =>
        {
            ChrisTitusIntegrationService.OpenPowerShellProfileSource();
            await Task.CompletedTask;
        });
        return (install, restore, auto, source);
    }
}

