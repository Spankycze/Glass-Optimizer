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

    private Task BuildRestorePageAsyncPhase(CancellationToken token, System.Diagnostics.Stopwatch phase, long heroMs, long historyStart, StackPanel surfaceHost, StackPanel history)
    {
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
}
