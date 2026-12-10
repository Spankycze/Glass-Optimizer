using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CompleteOverviewDashboardAsyncPhase(Task<OverviewSnapshot> snapshotTask, TextBlock cpu, TextBlock gpu, TextBlock ram, TextBlock disk, TextBlock os, TextBlock board, TextBlock power, TextBlock network, TextBlock driver, TextBlock history, TextBlock windows, CancellationToken token, int generation, Task<TweakBatchOverviewSnapshot>? injectedHistory, OverviewTextRefs? statusRefs, bool snapshotLoaded)
    {
        try
        {
            await Task.Yield();
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            SafeTaskService.Forget(
                CompleteOverviewDriverAsync(driver, token, generation),
                "overview",
                "Deferred overview GPU driver");
            // Keep UI-owned status and tweak-cache reads on the WinUI dispatcher.
            // ConfigureAwait(false) here allowed continuations to enumerate live
            // List<TweakDefinition> values on a ThreadPool thread during navigation.
            var s = await snapshotTask;
            snapshotLoaded = true;
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                CompleteOverviewSnapshotTextsPhase(statusRefs, token, generation, s, cpu, gpu, ram, disk, os, board, power, network, windows);
            });

            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            var tweakHistory = await (injectedHistory ?? TweakBatchHistoryService.ReadOverviewSnapshotAsync(4, 120, token));
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            var recent = tweakHistory.Recent;
            var expectedTweakStates = tweakHistory.ExpectedStates;
            var detectedTweakStates = GetDetectedTweakStates();
            var mergedTweakStates = MergeActiveTweakStates(expectedTweakStates, detectedTweakStates);
            int expectedActiveTweaks = expectedTweakStates.Count(x => x.Value);
            int detectedActiveTweaks = detectedTweakStates.Count(x => x.Value);
            int activeTweaks = mergedTweakStates.Count(x => x.Value);
            string activeSource = detectedTweakStates.Count > 0
                ? (expectedTweakStates.Count > 0
                    ? $"ověřeno {detectedTweakStates.Count} + historie"
                    : $"ověřeno {detectedTweakStates.Count}")
                : "historie";
            string activeLogSignature = $"{activeTweaks}|{expectedActiveTweaks}|{expectedTweakStates.Count}|{detectedActiveTweaks}|{detectedTweakStates.Count}|{mergedTweakStates.Count}";
            DateTime activeLogNow = DateTime.UtcNow;
            if (OverviewDiagnosticLogPolicy.ShouldLog(_overviewActiveTweaksLogSignature,
                    activeLogSignature, _overviewActiveTweaksLastLogUtc, activeLogNow))
            {
                _overviewActiveTweaksLogSignature = activeLogSignature;
                _overviewActiveTweaksLastLogUtc = activeLogNow;
                LogService.Info("overview",
                    $"OVERVIEW_ACTIVE_TWEAKS active={activeTweaks} expectedActive={expectedActiveTweaks} expectedKnown={expectedTweakStates.Count} detectedActive={detectedActiveTweaks} detectedKnown={detectedTweakStates.Count} mergedKnown={mergedTweakStates.Count}");
            }
            string historyText = BuildOverviewActiveTweakStatusText(
                activeTweaks,
                mergedTweakStates.Count,
                activeSource,
                recent.Length == 0 ? null : recent[0].Time);
            DispatcherQueue.TryEnqueue(() =>
            {
                CompleteOverviewHistoryTextPhase(statusRefs, token, generation, history, historyText);
            });


        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || _windowLifetimeCts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("overview", "Overview data failed", ex);
            // Complete each independent card even when the other data source
            // fails: otherwise History remains at "Načítám..." indefinitely.
            // Ownership checks prevent an older navigation from repainting a
            // replacement Overview tree after cancellation or retry.
            if (snapshotLoaded)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (CanPublishOverviewStatus(statusRefs, token, generation))
                        SetOverviewTextIfChanged(history, "Historie tweaků je dočasně nedostupná");
                });
            }
            else
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (CanPublishOverviewStatus(statusRefs, token, generation))
                        ApplyOverviewSystemStatus(statusRefs, "●  Systém se nepodařilo načíst");
                });
            }
        }
    }
}
