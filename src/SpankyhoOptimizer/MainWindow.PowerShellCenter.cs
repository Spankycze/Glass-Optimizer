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
    private TextBlock? _cttPowerShellProfileStatus;
    private int _psCenterLoadGeneration;

    private void BuildPowerShellCenterExtras(CancellationToken token)
    {
        var (generation, refreshState) = BuildPowerShellCenterStatusPhase();
        var (install, restore, auto, source) = BuildPowerShellCenterButtonsPhase(token, generation, refreshState);
        BuildPowerShellCenterBodyPhase(token, generation, refreshState, install, restore, auto, source);
    }

    private async Task CheckChrisTitusUpdatesAsync(CancellationToken token, int generation, TextBlock? profileLabel)
    {
        try
        {
            bool profileUpdate = await ChrisTitusIntegrationService.CheckForProfileUpdateAsync(token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _psCenterLoadGeneration || _section != "powershell") return;
                if (profileUpdate && profileLabel != null && ReferenceEquals(_cttPowerShellProfileStatus, profileLabel))
                    profileLabel.Text += " • NOVÁ VERZE K DISPOZICI";
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { LogService.Info("powershell", "GitHub update check unavailable: " + ex.Message); }
    }

    internal async Task RunPowerShellCenterSmokeAsync()
    {
        await ShowSectionAsync("powershell");

        for (int i = 0; i < 40 &&
             (_cttPowerShellProfileStatus == null || string.IsNullOrWhiteSpace(_cttPowerShellProfileStatus.Text)); i++)
            await Task.Delay(50);

        if (_cttPowerShellProfileStatus == null ||
            string.IsNullOrWhiteSpace(_cttPowerShellProfileStatus.Text))
            throw new InvalidOperationException("Titus PowerShell UI nebylo vytvořeno do 2 s.");
        if (_cttPowerShellProfileStatus.Text?.Contains("Auto-update:", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Titus PowerShell status neobsahuje auto-update stav.");

        var profile = ChrisTitusIntegrationService.GetPowerShellProfileStatus();
        if (string.IsNullOrWhiteSpace(profile.Detail))
            throw new InvalidOperationException("Titus PowerShell status je prázdný.");

            LogService.Info("TITUS_POWERSHELL_SMOKE_OK profileManaged=" + profile.Installed +
                " autoUpdate=" + ChrisTitusIntegrationService.GetProfileAutoUpdateEnabled());
    }
}
