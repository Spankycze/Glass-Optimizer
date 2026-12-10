using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (int Generation, StackPanel Host, TextBlock Status) BuildWindowsModernizerShellPhase()
    {
        int generation = _navigationGeneration;
        var host = new StackPanel { Spacing = 8 };
        var status = new TextBlock
        {
            Text = "Načítám stav řízeného spuštění…",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        void RefreshStartupState()
        {
            WindowsModernizerSnapshot current = WindowsModernizerService.ReadSnapshot();
            status.Text = $"Zpoždění Startu={(current.StartupDelayOff ? "0 ms" : "Výchozí")} • Spotify odklad={(current.SpotifyDelayed ? "ON" : "OFF")}";
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(PrimaryQuickButton("Použít řízené spuštění", async () =>
        {
            try
            {
                await WindowsModernizerService.ApplyStartupProfileAsync(_windowLifetimeCts.Token);
                StartupManagerService.InvalidateCache(invalidateTaskScheduler: true);
                RefreshStartupState();
                WindowsModernizerSnapshot verified = WindowsModernizerService.ReadSnapshot();
                if (!verified.StartupDelayOff || !verified.SpotifyDelayed)
                    throw new InvalidOperationException("Ověřený stav řízeného spuštění neodpovídá cíli (StartupDelay/Spotify).");
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        actions.Children.Add(QuickButton("Obnovit původní", async () =>
        {
            try
            {
                await WindowsModernizerService.RestoreStartupProfileAsync(_windowLifetimeCts.Token);
                StartupManagerService.InvalidateCache(invalidateTaskScheduler: true);
                RefreshStartupState();
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Verified, status.Text);
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                ShowActionFeedback("Řízené spuštění", ActionFeedbackKind.Failed, ex.Message);
            }
        }));
        host.Children.Add(actions);
        host.Children.Add(ActionCard(
            "60s kontrola po přihlášení",
            "Změří po 60 sekund CPU a private RAM procesů a ukáže nejaktivnější položky bez změn systému.",
            "Spustit kontrolu",
            async () =>
            {
                try
                {
                    status.Text = "Probíhá 60s kontrola po přihlášení…";
                    status.Text = await WindowsModernizerService.RunPostLoginAuditAsync(60, _windowLifetimeCts.Token);
                    ShowActionFeedback("Kontrola po přihlášení", ActionFeedbackKind.Info, status.Text);
                }
                catch (Exception ex)
                {
                    status.Text = ex.Message;
                    ShowActionFeedback("Kontrola po přihlášení", ActionFeedbackKind.Failed, ex.Message);
                }
            }));
        host.Children.Add(status);
        ContentStack.Children.Add(BuildSectionSurface(
            "startup",
            "Řízené spuštění",
            "Spotify 35 s • bez zpoždění Startu • vratné změny • kontrola po přihlášení",
            host));
        return (generation, host, status);
    }
}

