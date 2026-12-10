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
    private int _updateStatusLoadGeneration;
    private Task BuildWindowsUpdateCenterAsync(CancellationToken token)
    {
        var phase = System.Diagnostics.Stopwatch.StartNew();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _updateActionsHost = actions;
        _updateActionsRendered = 0;
        _updateActionsQueued = false;
        _updateActionsGeneration++;
        long actionsMs = phase.ElapsedMilliseconds;
        ContentStack.Children.Add(BuildSectionHero("update", "Windows servicing", "Windows Update Center", "Načítám stav Windows Update…", actions));
        long heroMs = phase.ElapsedMilliseconds - actionsMs;
        var body = new StackPanel { Spacing = 7 };
        _updateStatusBody = body;
        body.Children.Add(new TextBlock { Text = "Načítám pending restart, služby a poslední chyby…", Foreground = TextSecondaryBrush() });
        ContentStack.Children.Add(BuildSectionSurface("update", "Stav Windows Update", "Aktuální stav + čekající restart + poslední chyby", body));
        long surfaceMs = phase.ElapsedMilliseconds - actionsMs - heroMs;
        ScheduleWindowsUpdateActions(token);
        long kickoffMs = phase.ElapsedMilliseconds - actionsMs - heroMs - surfaceMs;
        return Task.CompletedTask;
    }

    private void ScheduleWindowsUpdateActions(CancellationToken token, bool restartQueue = false)
    {
        if (_updateActionsHost == null || _updateActionsRendered >= 3) return;
        if (restartQueue)
        {
            _updateActionsGeneration++;
            _updateActionsQueued = false;
        }
        if (_updateActionsQueued) return;
        int generation = _updateActionsGeneration;
        _updateActionsQueued = true;
        QueueWindowsUpdateAction(token, generation);
    }

    private void QueueWindowsUpdateAction(CancellationToken token, int generation)
    {
        // A rejected low-priority enqueue must release the pending bit so the
        // Windows Update action batches can be scheduled again.
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _updateActionsGeneration) return;
            if (token.IsCancellationRequested || _section != "update" || _updateActionsHost == null)
            {
                _updateActionsQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            switch (_updateActionsRendered)
            {
                case 0:
                {
                    var pauseButton = PrimaryQuickButton("Načítám stav…", async () =>
                    {
                        int actionGeneration = _updateActionsGeneration;
                        await AdvancedCenterService.SetWindowsUpdatePauseAsync(!_updatePausedState);
                        bool refresh = actionGeneration == _updateActionsGeneration && _section == "update";
                        InvalidateUpdatePageCache();
                        if (refresh) await ShowSectionAsync("update");
                    });
                    pauseButton.IsEnabled = false;
                    _updatePauseButton = pauseButton;
                    _updateActionsHost.Children.Add(pauseButton);
                    if (_updateStatusBody != null)
                        SafeTaskService.Forget(
                            LoadWindowsUpdateCenterAsync(_updateStatusBody, pauseButton, token),
                            "update", "Windows Update status");
                    break;
                }
                case 1:
                    _updateActionsHost.Children.Add(QuickButton("Vyhledat aktualizace", () =>
                    {
                        ProcessRunner.Open("ms-settings:windowsupdate");
                        return Task.CompletedTask;
                    }));
                    break;
                case 2:
                    _updateActionsHost.Children.Add(QuickButton("Opravit komponenty", async () =>
                    {
                        int actionGeneration = _updateActionsGeneration;
                        bool completed = await RunCancellableWithProgressAsync(
                            "Windows Update repair",
                            "DISM RestoreHealth + SFC…",
                            token => AdvancedCenterService.RepairWindowsUpdateAsync(token));
                        if (!completed)
                        {
                            LogService.Info("update", "Windows Update repair cancelled by user.");
                            return;
                        }
                        ShowActionFeedback(
                            "Windows Update repair",
                            ActionFeedbackKind.Applied,
                            "DISM/SFC oprava komponent doběhla. Obnovuji skutečný stav Windows Update.");
                        bool refresh = actionGeneration == _updateActionsGeneration && _section == "update";
                        InvalidateUpdatePageCache();
                        if (refresh) await ShowSectionAsync("update");
                    }));
                    break;
            }

            _updateActionsRendered++;

            if (_updateActionsRendered < 3)
                QueueWindowsUpdateAction(token, generation);
            else
                _updateActionsQueued = false;
        })) _updateActionsQueued = false;
    }


    private TextBlock? _componentAdvisorCount;
    private string? _componentAdvisorSub;


}
