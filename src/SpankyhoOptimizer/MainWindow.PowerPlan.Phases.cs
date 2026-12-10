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

    private async Task<(bool Handled, PowerPlanSnapshot Snapshot, System.Diagnostics.Stopwatch Perf, long SnapshotReadyMs)> BuildPowerSnapshotPhaseAsync(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var snapshot = PowerPlanStateService.TryGetFreshSnapshot();
        if (snapshot == null)
        {
            // The normal registry-backed path completes synchronously in only a few ms.
            // Use it immediately to avoid a visible loading-shell -> rebuild flash.
            // If powercfg fallback is required, keep the existing non-blocking loading path.
            var readTask = PowerPlanStateService.ReadAsync(token);
            if (readTask.IsCompletedSuccessfully)
            {
                snapshot = await readTask;
            }
            else
            {
                BuildPowerLoading(token);
                if (Interlocked.CompareExchange(ref _powerPageRefreshInFlight, 1, 0) == 0)
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "power")
                        {
                            Interlocked.Exchange(ref _powerPageRefreshInFlight, 0);
                            return;
                        }
                        SafeTaskService.Forget(LoadPowerSnapshotAndRefreshAsync(token, generation), "power", "Lazy power snapshot");
                    });
                if (perf.ElapsedMilliseconds >= 10)
                    LogService.Info("performance", $"POWER_UI_PHASE mode=loading totalMs={perf.ElapsedMilliseconds}");
                return (true, snapshot, perf, 0);
            }
        }
        long snapshotReadyMs = perf.ElapsedMilliseconds;
        if (TryAttachPowerPageCache(token))
        {
            if (perf.ElapsedMilliseconds >= 5)
                LogService.Info("performance", $"POWER_UI_PHASE mode=cache attachMs={perf.ElapsedMilliseconds}");
            return (true, snapshot, perf, snapshotReadyMs);
        }
        return (false, snapshot, perf, snapshotReadyMs);
    }

    private async Task BuildPowerSectionsPhaseAsync(CancellationToken token, PowerPlanSnapshot snapshot, System.Diagnostics.Stopwatch perf, long snapshotReadyMs)
    {
        token.ThrowIfCancellationRequested();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _powerActionsHost = actions;
        long dataReadyMs = perf.ElapsedMilliseconds;
        long actionMs = dataReadyMs - snapshotReadyMs;
        ContentStack.Children.Add(BuildModernSectionHero(
            "power",
            "Gaming Power Plan",
            "Výkonový profil, chování CPU a režim spánku s průběžným ověřením.",
            snapshot.ActivePlan,
            "Recommended • HW-aware • login guard"));

        var aiPowerHost = new StackPanel();
        _aiPowerControlsHost = aiPowerHost;
        ContentStack.Children.Add(aiPowerHost);
        SafeTaskService.Forget(LoadAiPowerControlsAsync(aiPowerHost, _navigationGeneration, token),
            "ai-runtime", "Deferred AI power controls");
        var summaryHost = new StackPanel();
        int pageGeneration = _navigationGeneration;
        _powerSummaryHost = summaryHost;
        _powerSummarySnapshot = snapshot;
        _powerActionsSnapshot = snapshot;
        ContentStack.Children.Add(summaryHost);
        SchedulePowerSummary(summaryHost, snapshot, actions, token, pageGeneration);
        SchedulePowerActions(actions, snapshot, token, pageGeneration);
        long summaryMs = perf.ElapsedMilliseconds - dataReadyMs;
        var primaryRecommendedList = new List<PowerSettingState>(snapshot.Settings.Count);
        var adaptiveDetailsList = new List<PowerSettingState>();
        var advancedList = new List<PowerSettingState>();
        foreach (PowerSettingState setting in snapshot.Settings)
        {
            if (IsAdvancedPowerSetting(setting.Id))
            {
                advancedList.Add(setting);
                continue;
            }

            if (IsAdaptiveDetailPowerSetting(setting.Id))
                adaptiveDetailsList.Add(setting);
            else
                primaryRecommendedList.Add(setting);
        }

        PowerSettingState[] primaryRecommended = primaryRecommendedList.ToArray();
        PowerSettingState[] adaptiveDetails = adaptiveDetailsList.ToArray();
        PowerSettingState[] advanced = advancedList.ToArray();
        long splitMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs;
        long recommendedHeaderMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs;
        var recommendedDetails = new StackPanel { Spacing = 8 };
        var recommendedHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
        _powerRecommendedHost = recommendedHost;
        _powerRecommendedSettings = primaryRecommended;
        _powerRecommendedRendered = 0;
        _powerRecommendedQueued = false;
        _powerRecommendedQueuedGeneration = -1;
        recommendedDetails.Children.Add(recommendedHost);
        SchedulePowerRecommendedCards(token);
        long primaryGridMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs - recommendedHeaderMs;
        recommendedDetails.Children.Add(BuildAdaptivePowerDetails(adaptiveDetails));
        ContentStack.Children.Add(BuildFlatSectionHeader(
            $"Recommended detaily ({primaryRecommended.Length + adaptiveDetails.Length})",
            "CPU, EPP, parking, sleep, display a další HW-aware hodnoty"));
        ContentStack.Children.Add(recommendedDetails);
        long adaptiveMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs - recommendedHeaderMs - primaryGridMs;
        long advancedHeaderMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs - recommendedHeaderMs - primaryGridMs - adaptiveMs;
        ContentStack.Children.Add(BuildFlatSectionHeader(
            "Advanced power settings",
            "Ruční volby mimo Recommended profil"));
        var advancedHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
        _powerAdvancedHost = advancedHost;
        _powerAdvancedSettings = advanced;
        _powerAdvancedRendered = 0;
        _powerAdvancedQueued = false;
        _powerAdvancedQueuedGeneration = -1;
        ContentStack.Children.Add(advancedHost);
        SchedulePowerAdvancedCards(token);
        long advancedGridMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs - recommendedHeaderMs - primaryGridMs - adaptiveMs - advancedHeaderMs;
        CapturePowerPageCache();
        long cacheMs = perf.ElapsedMilliseconds - dataReadyMs - summaryMs - splitMs - recommendedHeaderMs - primaryGridMs - adaptiveMs - advancedHeaderMs - advancedGridMs;
        if (perf.ElapsedMilliseconds >= 5)
            LogService.Info("performance", $"POWER_UI_PHASE mode=rebuild snapshotMs={snapshotReadyMs} actionMs={actionMs} dataMs={dataReadyMs} summaryMs={summaryMs} splitMs={splitMs} recommendedHeaderMs={recommendedHeaderMs} primaryGridMs={primaryGridMs} adaptiveMs={adaptiveMs} advancedHeaderMs={advancedHeaderMs} advancedGridMs={advancedGridMs} cacheMs={cacheMs} totalMs={perf.ElapsedMilliseconds} settings={snapshot.Settings.Count} recommended={primaryRecommended.Length + adaptiveDetails.Length} advanced={advanced.Length}");
    }
}

