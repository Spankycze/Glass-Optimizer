using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // Defer the heavier detail-only probes until the built-in disclosure
    // is opened. Keep all Windows power settings untouched.
    private async Task LoadAiPowerDetailsAsync(
        StackPanel host, Expander disclosure, StackPanel details,
        int generation, string? eppEvidence, CancellationToken token, Action<bool> completed)
    {
        bool success = false;
        bool IsCurrent() =>
            !token.IsCancellationRequested &&
            generation == _navigationGeneration &&
            _section == "power" &&
            ReferenceEquals(host, _aiPowerControlsHost) &&
            _aiPowerControlsRefreshState.IsActiveDisclosure(disclosure) &&
            disclosure.IsExpanded;

        try
        {
            if (!IsCurrent()) return;
            // The expensive probes are kept off the UI thread. Cache a
            // small immutable summary instead of large setting collections.
            AiPowerDetailsSnapshot data = await Task.Run(() =>
            {
                var system = AiSystemResourceManagerService.ReadHealth();
                var plan = PowerPlanStateService.TryGetFreshSnapshot();
                var managed = AdaptivePowerRuntimeService.ReadManagedSettings(plan?.ActiveGuid);
                string managedText = AiPowerCompactPresentationPolicy.ManagedSummary(
                    managed.Count,
                    string.Join(" • ", managed.Take(4)
                        .Select(x => $"{x.Name} {x.Original}→{x.Current}")));
                DateTime sampledUtc = DateTime.UtcNow;
                string systemText = system is { } health &&
                    AiSystemSmoothnessGuardService.IsFresh(
                        health.UpdatedUtc, sampledUtc, TimeSpan.FromMinutes(5))
                    ? $"Spravované: služby {health.ServiceManaged}, úlohy {health.TaskManaged}, ovladače {health.DeviceManaged}."
                    : "Správa služeb, úloh a ovladačů se aktualizuje při vhodném klidovém okně.";
                return new AiPowerDetailsSnapshot(
                    plan?.ActiveGuid ?? "", managedText, systemText, sampledUtc);
            }, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent()) return;
            // Never display a snapshot sampled from another active power
            // scheme after a user changed the plan during this worker read.
            if (_powerSummarySnapshot?.ActiveGuid is { } currentGuid &&
                !string.Equals(data.PlanGuid, currentGuid, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "Napájecí plán se změnil během načítání AI podrobností.");

            _aiPowerDetailsSnapshotCache.Store(data);
            RenderAiPowerDetails(details, data, eppEvidence);
            SchedulePageScrollPolicyRefresh();
            success = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("ai-runtime", "Expanded power details load failed", ex);
            if (IsCurrent())
            {
                details.Children.Clear();
                details.Children.Add(new TextBlock
                {
                    Text = "Podrobnosti se nepodařilo načíst. Zkus je znovu rozbalit.",
                    FontSize = 11,
                    Foreground = TextSecondaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }
        finally { completed(success); }
    }

    private async Task LoadAiPowerControlsAsync(StackPanel host, int generation, CancellationToken token)
    {
        if (!_aiPowerControlsRefreshState.TryBegin(host, generation)) return;
        try
        {
            var data = await Task.Run(() =>
            {
                var config = AiSystemResourceManagerService.LoadConfig();
                var profile = FanProfileService.Load();
                var agent = FanProfileService.ReadHealthStatus();
                var runtime = AdaptivePowerRuntimeService.ReadStatus();
                var pressure = AiSystemSmoothnessGuardService.ReadCurrent();
                return (config, profile, agent, runtime, pressure);
            }, token);
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "power" ||
                !_aiPowerControlsRefreshState.IsCurrent(host, generation)) return;
            var config = data.config;
            bool agentLive = data.agent is not null &&
                AiSystemSmoothnessGuardService.IsFresh(
                    data.agent.UpdatedUtc, DateTime.UtcNow, TimeSpan.FromSeconds(12));
            bool runtimeLive = data.runtime is not null &&
                AdaptivePowerRuntimeService.IsStatusFresh(data.runtime, DateTime.UtcNow);
            bool aiControlsPower = config.Enabled && config.PowerPlanEnabled &&
                data.profile.AiSmartRuntimeEnabled && agentLive && runtimeLive &&
                !data.runtime!.Mode.StartsWith("Observation", StringComparison.OrdinalIgnoreCase);
            // A routine 3-second status refresh should update existing
            // TextBlocks, not recreate the interactive WinUI control tree.
            bool toggleEnabled = config.Enabled && config.PowerPlanEnabled;
            string statusText = AiPowerCompactPresentationPolicy.Status(
                agentLive, runtimeLive, aiControlsPower,
                data.agent?.ProcessId, data.runtime?.Mode,
                data.runtime?.Epp, data.runtime?.Boost);
            bool hasPressure = data.pressure is not null;
            string pressureText = data.pressure is { } currentPressure
                ? AiPowerCompactPresentationPolicy.Pressure(
                    currentPressure.CpuLoadPercent,
                    currentPressure.UsedRamPercent, currentPressure.FreeRamGiB)
                : "";
            bool pressureWarning = data.pressure?.State is "CPU pressure" or
                "Memory pressure" or "Disk pressure" or "Disk latency";
            var previous = _aiPowerLiveView;
            bool detailsFresh = _aiPowerDetailsSnapshotCache.TryGet(
                _powerSummarySnapshot?.ActiveGuid, DateTime.UtcNow, out _);
            if (TryUpdateAiPowerLiveView(previous, host, toggleEnabled, aiControlsPower, statusText, pressureText, hasPressure, pressureWarning, detailsFresh, data.runtime))
                return;
            BuildAiPowerControlsPanel(host, generation, token, toggleEnabled, aiControlsPower, statusText, pressureText, hasPressure, pressureWarning, data.runtime);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("ai-runtime", "Power controls load failed", ex);
        }
        finally
        {
            _aiPowerControlsRefreshState.Complete(host, generation);
        }
    }
}
