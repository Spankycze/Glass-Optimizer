using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Task BuildRestorePageAsync(CancellationToken token)
    {
        if (TryAttachRestorePageCache(token)) return Task.CompletedTask;
        var phase = System.Diagnostics.Stopwatch.StartNew();
        var heroHost = new StackPanel();
        ContentStack.Children.Add(heroHost);
        long heroMs = phase.ElapsedMilliseconds;
        int restoreGeneration = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || restoreGeneration != _navigationGeneration ||
                _section != "restore" || heroHost.Children.Count != 0)
                return;

            var heroSw = System.Diagnostics.Stopwatch.StartNew();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            actions.Children.Add(PrimaryQuickButton("Vytvořit bod obnovení", async () =>
            {
                bool ok = await WindowsActions.CreateRestorePointAsync();
                ShowActionFeedback(
                    "Bod obnovení",
                    ok ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed,
                    ok ? "Bod obnovení byl vytvořen." : "Windows bod obnovení nevytvořil.");
                await ShowMessageAsync("Bod obnovení", ok ? "Bod obnovení byl vytvořen." : "Windows bod obnovení nevytvořil.");
            }));
            actions.Children.Add(QuickButton("Obnovení systému", () => { ProcessRunner.Open("rstrui.exe"); return Task.CompletedTask; }));
            heroHost.Children.Add(BuildSectionHero("restore", "Centrum obnovy", "Obnova systému", "Historie změn a vratné dávky se načítají na pozadí", actions));
            LogService.Info("performance", $"RESTORE_HERO_DEFERRED ms={heroSw.ElapsedMilliseconds}");
        });
        long historyStart = phase.ElapsedMilliseconds;
        var surfaceHost = new StackPanel();
        _restoreSurfaceHost = surfaceHost;
        _restoreSurfaceStage = 0;
        ContentStack.Children.Add(surfaceHost);

        var history = new StackPanel { Spacing = 6 };
        _restoreHistoryHost = history;
        history.Children.Add(new TextBlock { Text = "Načítám historii změn…", Foreground = TextSecondaryBrush() });
        long historyMs = phase.ElapsedMilliseconds - historyStart;

        long undoStart = phase.ElapsedMilliseconds;
        var batchHost = new StackPanel { Spacing = 8 };
        _restoreBatchHost = batchHost;
        batchHost.Children.Add(new TextBlock { Text = "Načítám historii vrácení změn…", Foreground = TextSecondaryBrush() });
        long undoMs = phase.ElapsedMilliseconds - undoStart;
        ContentStack.Children.Add(ActionCard("Vrátit úpravy registru", "Obnoví původní hodnoty registru uložené Optimizerem.", "Obnovit registr", async () =>
        {
            try
            {
                await TweakFactory.Backups.RestoreAllAsync();
                InvalidateRestorePageCache();
                ShowActionFeedback("Obnova registru", ActionFeedbackKind.Verified, "Uložené hodnoty registru byly obnoveny.");
                await ShowMessageAsync("Obnova", "Uložené hodnoty registru byly obnoveny.");
            }
            catch (AggregateException ex)
            {
                // RestoreAll attempts independent items and reports partial
                // failures. Never emit the success toast on this path.
                InvalidateRestorePageCache();
                string details = RegistryRestoreFeedbackService.FormatPartialRestore(ex);
                LogService.Error("restore", "Partial registry RestoreAll failure", ex);
                ShowActionFeedback("Obnova registru", ActionFeedbackKind.Failed, details);
                await ShowMessageAsync("Obnova registru není úplná", details);
            }
        }));
        long actionMs = phase.ElapsedMilliseconds - heroMs - historyMs - undoMs;
        long tailStart = phase.ElapsedMilliseconds;
        SafeTaskService.Forget(
            AddSnapshotCenterAsync(_navigationGeneration, token),
            "restore",
            "Snapshot center");
        long snapshotKickoffMs = phase.ElapsedMilliseconds - tailStart;
        QueueRestoreSurfaceBatch(surfaceHost, history, batchHost, _navigationGeneration, token);
        long surfaceKickoffMs = phase.ElapsedMilliseconds - tailStart - snapshotKickoffMs;
        CaptureRestorePageCache();
        long cacheMs = phase.ElapsedMilliseconds - tailStart - snapshotKickoffMs - surfaceKickoffMs;
        SafeTaskService.Forget(LoadRestoreHistoryAsync(history, batchHost, token), "restore", "Restore history");
        long historyKickoffMs = phase.ElapsedMilliseconds - tailStart - snapshotKickoffMs - surfaceKickoffMs - cacheMs;
        LogService.Info("performance", $"RESTORE_UI_PHASE heroMs={heroMs} historyMs={historyMs} undoMs={undoMs} actionMs={actionMs} snapshotKickoffMs={snapshotKickoffMs} surfaceKickoffMs={surfaceKickoffMs} cacheMs={cacheMs} historyKickoffMs={historyKickoffMs} renderMs={phase.ElapsedMilliseconds} deferredSurfaces=true");
        return Task.CompletedTask;
    }

    private void QueueRestoreSurfaceBatch(
        StackPanel surfaceHost,
        StackPanel history,
        StackPanel batchHost,
        int generation,
        CancellationToken token)
    {
        if (_restoreSurfaceBatchQueued || _restoreSurfaceStage >= 2) return;
        _restoreSurfaceBatchQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _restoreSurfaceBatchQueued = false;
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "restore" ||
                !ReferenceEquals(_restoreSurfaceHost, surfaceHost)) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int stage = _restoreSurfaceStage;
            if (stage == 0)
            {
                surfaceHost.Children.Add(BuildSectionSurface("restore", "Historie změn", "Posledních 30 operací a obnovitelná odebrání", history));
                _restoreSurfaceStage = 1;
            }
            else if (stage == 1)
            {
                surfaceHost.Children.Add(BuildSectionSurface("restore", "Undo historie", "Každou dávku tweaků lze vrátit samostatně", batchHost));
                _restoreSurfaceStage = 2;
            }

            LogService.Info("performance", $"RESTORE_SURFACE_BATCH stage={stage} ms={sw.ElapsedMilliseconds}");
            if (_restoreSurfaceStage < 2)
                SafeTaskService.Forget(
                    QueueNextRestoreSurfaceBatchAsync(surfaceHost, history, batchHost, generation, token),
                    "restore",
                    "Restore surface pacing");
        })) _restoreSurfaceBatchQueued = false;
    }

    private async Task QueueNextRestoreSurfaceBatchAsync(
        StackPanel surfaceHost,
        StackPanel history,
        StackPanel batchHost,
        int generation,
        CancellationToken token)
    {
        try
        {
            await Task.Delay(8, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration) return;
            QueueRestoreSurfaceBatch(surfaceHost, history, batchHost, generation, token);
        }
        catch (OperationCanceledException) { }
    }
}
