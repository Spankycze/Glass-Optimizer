using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task RenderAiRuntimeBodyAsync(
        StackPanel host, AiRuntimePageSnapshot snapshot, int generation, CancellationToken token)
    {
        async Task NextStageAsync(string _)
        {
            token.ThrowIfCancellationRequested();
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => tcs.TrySetResult(true)))
                throw new OperationCanceledException("Runtime dispatcher is shutting down.", token);
            await tcs.Task.WaitAsync(token);
            ThrowIfNavigationStale(generation, token);
        }

        FanProfile profile = snapshot.Profile;
        FanAgentHealth? health = snapshot.FanHealth;
        AiSystemRuntimeConfig systemConfig = snapshot.Config;
        AiSystemRuntimeHealth? systemHealth = snapshot.SystemHealth;
        AdaptivePowerRuntimeStatus? powerStatus = snapshot.PowerStatus;
        // Persisted health may be future-dated after a clock correction.
        // Reuse the existing strict UTC freshness policy: fail closed, never
        // display a frozen future sample as ONLINE / current CPU evidence.
        DateTime nowUtc = DateTime.UtcNow;
        bool fresh = health != null && AiSystemSmoothnessGuardService.IsFresh(
            health.UpdatedUtc, nowUtc, TimeSpan.FromSeconds(10));
        bool systemFresh = systemHealth != null && AiSystemSmoothnessGuardService.IsFresh(
            systemHealth.UpdatedUtc, nowUtc, TimeSpan.FromMinutes(5));
        bool powerFresh = AdaptivePowerRuntimeService.IsStatusFresh(
            powerStatus, nowUtc, TimeSpan.FromMinutes(2));
        string workload = powerFresh ? powerStatus!.Workload : "—";
        string agentState = fresh ? "ONLINE" : "STALE";
        host.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric("Fan Agent", agentState, fresh ? "Spuštěno" : "Stav není aktuální", fresh ? "SpankySuccessBrush" : "SpankyWarningBrush"),
            BuildDashboardMetric("Uspané", systemFresh ? systemHealth!.Sleeping.ToString() : "—", "Služby a úlohy", "SpankySuccessBrush"),
            BuildDashboardMetric("Napájení", systemConfig.PowerPlanEnabled ? "AI" : "Ručně", "Správa plánu", "SpankyInfoBrush"),
            BuildDashboardMetric("CPU", fresh ? $"{health!.LoadPercent:0} %" : "—", workload, "SpankyInfoBrush")));

        await NextStageAsync("metrics");
        BuildAiRuntimePanel(host, profile, systemConfig, systemHealth, powerStatus, systemFresh);

        await NextStageAsync("runtime");
        (var scope, var maintenanceCard, var actionsHost) = BuildAiRuntimeScopeSection(generation, token, systemConfig);
        await NextStageAsync("maintenance");
        (var selfCard, var safetyCard) = BuildAiRuntimeSelfSafety(generation, token, systemConfig);
        // One readable vertical hierarchy, not four uneven nested expanders
        // squeezed into two columns. Everything is always visible.
        var dashboard = new StackPanel { Spacing = 10 };
        dashboard.Children.Add(maintenanceCard);
        dashboard.Children.Add(selfCard);
        dashboard.Children.Add(safetyCard);

        host.Children.Add(dashboard);
        host.Children.Add(actionsHost);
        await BuildAiRuntimeGuardRepairAsync(generation, token, scope);

        // The only manual repair action for this guard sits beside its master
        // approval in AI Runtime, never duplicated in Settings or Network.
        scope.Children.Add(QuickButton("Opravit schválené registry (UAC)",
            RepairApprovedRegistryDefaultsAsync));
    }


    private sealed record AiActionSnapshot(
        int ItemCount, int Managed, int Sleeping, int Blocked,
        int ManualRecoveryRequired,
        AiRuntimeBlockedSummaryPolicy.Summary BlockBreakdown,
        AiSystemRuntimeItemState[] VisibleItems, AiSystemActionHistoryEntry[] History);


}
