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

    private sealed class PowerShellRefreshState
    {
        internal int Sequence { get; set; }
    }

    private (int Generation, PowerShellRefreshState RefreshState) BuildPowerShellCenterStatusPhase()
    {
        int generation = unchecked(++_psCenterLoadGeneration);
        _cttPowerShellProfileStatus = new TextBlock
        {
            Foreground = TextSecondaryBrush(),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        };
        return (generation, new PowerShellRefreshState());
    }

    private async Task PowerShellRefreshStatusesAsync(PowerShellRefreshState refreshState, CancellationToken token, int generation, int refreshSequence)
    {
            if (token.IsCancellationRequested || generation != _psCenterLoadGeneration ||
            _section != "powershell") return;
        var profileLabel = _cttPowerShellProfileStatus;
        int navigationGeneration = _navigationGeneration;
        try
        {
            var status = await Task.Run(() =>
            {
                var profile = ChrisTitusIntegrationService.GetPowerShellProfileStatus();
                var auto = ChrisTitusIntegrationService.GetProfileAutoUpdateStatusLabel();
                return (profile, auto);
            }, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
            if (token.IsCancellationRequested || generation != _psCenterLoadGeneration ||
                refreshSequence != refreshState.Sequence ||
                    navigationGeneration != _navigationGeneration || _section != "powershell" ||
                    !ReferenceEquals(profileLabel, _cttPowerShellProfileStatus)) return;
                if (profileLabel != null)
                    {
                    profileLabel.Text = status.profile.Detail + "\n" + status.auto;
                    profileLabel.Foreground = status.profile.Installed
                        ? UiBrush("SpankySuccessBrush") : TextSecondaryBrush();
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("powershell", "Titus PowerShell status read failed", ex);
        }
    }

    private void PowerShellRefreshStatuses(PowerShellRefreshState refreshState, CancellationToken token, int generation)
    {
        int refreshSequence = ++refreshState.Sequence;
        SafeTaskService.Forget(PowerShellRefreshStatusesAsync(refreshState, token, generation, refreshSequence),
            "powershell", "Titus PowerShell status");
    }

    private (Button Install, Button Restore, Button Auto, Button Source) BuildPowerShellCenterButtonsPhase(CancellationToken token, int generation, PowerShellRefreshState refreshState)
    {
        return BuildPowerShellCenterButtonsPhasePhase(token, generation, refreshState);
    }

    private void BuildPowerShellCenterBodyPhase(CancellationToken token, int generation, PowerShellRefreshState refreshState, Button install, Button restore, Button auto, Button source)
    {
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = "Chris Titus PowerShell Profile",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        body.Children.Add(new TextBlock
        {
            Text = "Jediná podporovaná PowerShell integrace: profil pro PowerShell 7 z ChrisTitusTech/powershell-profile. Ostatní shell nástroje se už nenabízejí.",
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(_cttPowerShellProfileStatus);
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(install);
        actions.Children.Add(restore);
        actions.Children.Add(auto);
        actions.Children.Add(source);
        body.Children.Add(actions);

        ContentStack.Children.Add(BuildSectionSurface(
            "powershell",
            "Titus PowerShell",
            "GitHub commity • bezpečný rollback • pouze PowerShell profil",
            body));
        PowerShellRefreshStatuses(refreshState, token, generation);
        var profileStatusLabel = _cttPowerShellProfileStatus;
        SafeTaskService.Forget(CheckChrisTitusUpdatesAsync(token, generation, profileStatusLabel),
            "powershell", "Titus PowerShell GitHub update check");
    }
}

