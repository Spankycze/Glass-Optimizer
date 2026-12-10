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

    private async Task LoadWindowsUpdateCenterAsyncPhase(StackPanel body, Button pauseButton, CancellationToken token, int generation)
    {
        try
        {
            var s = await AdvancedCenterService.GetWindowsUpdateStatusAsync(token);
            var drift = await Task.Run(TweakDriftWatchdogService.LoadLast, token);
            if (token.IsCancellationRequested || _section != "update") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _updateActionsGeneration || _section != "update" || !ReferenceEquals(_updateStatusBody, body)) return;
                _updatePausedState = s.Paused;
                _updateStatusUiAt = DateTime.UtcNow;
                pauseButton.Content = s.Paused ? "Obnovit aktualizace" : "Pozastavit 7 dní";
                pauseButton.IsEnabled = true;
                body.Children.Clear();
                body.Children.Add(InsightRow("RESTART", s.RebootPending ? "Čeká restart" : "Není vyžadován"));
                body.Children.Add(InsightRow("SLUŽBY", s.Services));
                body.Children.Add(InsightRow("CHYBY", FormatRecentUpdateErrors(s.RecentErrorCount)));
                body.Children.Add(InsightRow("ODCHYLKY NASTAVENÍ", drift == null
                    ? "Zatím nekontrolováno"
                    : TweakDriftWatchdogService.FormatDriftSummary(drift)));
                if (drift?.Drifted.Length > 0)
                    body.Children.Add(new TextBlock
                    {
                        Text = "Windows změnil: " + string.Join(", ", drift.Drifted.Take(6).Select(x => x.Name)),
                        Foreground = UiBrush("SpankyWarningBrush"),
                        TextWrapping = TextWrapping.Wrap,
                        MaxLines = 3
                    });
                if (!string.IsNullOrWhiteSpace(s.LastError)) body.Children.Add(new TextBlock { Text = s.LastError, Foreground = UiBrush("SpankyWarningBrush"), TextWrapping = TextWrapping.Wrap, MaxLines = 4 });
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("update", "Windows Update Center status failed", ex);
            if (!token.IsCancellationRequested)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _updateActionsGeneration || _section != "update" || !ReferenceEquals(_updateStatusBody, body)) return;
                    pauseButton.Content = "Stav nedostupný";
                    pauseButton.IsEnabled = false;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Stav Windows Update se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", async () =>
                    {
                        pauseButton.Content = "Načítám stav…";
                        await LoadWindowsUpdateCenterAsync(body, pauseButton, token);
                    }));
                    ShowActionFeedback("Windows Update", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
        finally
        {
            if (_updateStatusLoadGeneration == generation)
                _updateStatusLoadPending = false;
        }
    }
}
