using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private async Task<(int Flow, double? QuietBaselineLoad, int QuietBaselineCount)> EvaluateServiceItemAsync(
        int offset,
        bool fastRecoveryOnly,
        List<string>? recoveryCandidates,
        int[]? serviceOrder,
        string[]? installedServiceCandidates,
        IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates,
        HashSet<string> unreadableServices,
        double? quietBaselineLoad,
        int quietBaselineCount,
        bool quietEnough,
        bool fullDiscovery,
        AiSystemRuntimeConfig config,
        AdaptivePowerRuntimeStatus? candidatePowerStatus,
        CancellationToken token)
    {
        string name = fastRecoveryOnly
            ? recoveryCandidates![offset] : installedServiceCandidates![serviceOrder![offset]];
        token.ThrowIfCancellationRequested();
        if (IsCriticalService(name))
        {
            SetBlocked("service", name, "critical denylist");
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        AiSystemRuntimeItemState state = GetState("service", name);
        if (AiMaintenanceWriteAheadPolicy.IsUnownedPending(state))
        {
            _recoverInterruptedTrials = true;
            SetBlocked("service", name,
                "pending journal without confirmed AI ownership; no Windows write");
            return (2, quietBaselineLoad, quietBaselineCount);
        }
        if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, DateTime.UtcNow))
            return (2, quietBaselineLoad, quietBaselineCount);
        if (!state.Managed && state.Rollbacks >= 2)
        {
            SetBlocked("service", name, "AI learned protection • opakovaně obnoveno systémem");
            return (2, quietBaselineLoad, quietBaselineCount);
        }

        try
        {
            (int flow, var status, var statusRunning) = EvaluateServicePreGate(quietEnough, serviceStates, unreadableServices, name, state);
            if (flow != 0) return (flow, quietBaselineLoad, quietBaselineCount);
            (flow, var controller) = await EvaluateServiceGateAsync(quietEnough, token, name, state, status, statusRunning).ConfigureAwait(false);
            using var controllerScope = controller;
            if (flow != 0) return (flow, quietBaselineLoad, quietBaselineCount);
            (flow, quietBaselineLoad, quietBaselineCount, state, var baselineLoad) = ObserveServiceCandidate(config, quietBaselineLoad, quietBaselineCount, name, state);
            if (flow != 0) return (flow, quietBaselineLoad, quietBaselineCount);
            flow = StartServiceTrial(candidatePowerStatus, config, name, state, status, controller, baselineLoad);
            return (flow, quietBaselineLoad, quietBaselineCount);
        }
        catch (Exception ex)
        {
            if (AiMaintenanceWriteAheadPolicy.IsPending(GetState("service", name)))
                _recoverInterruptedTrials = true;
            SetBlocked("service", name, ex.GetBaseException().Message);
        }
        return (0, quietBaselineLoad, quietBaselineCount);
    }

    private (int Flow, ServiceControllerStatus Status, bool StatusRunning) EvaluateServicePreGate(bool quietEnough, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, HashSet<string> unreadableServices, string name, AiSystemRuntimeItemState state)
    {
        if (!serviceStates.TryGetValue(name, out ServiceControllerStatus status))
        {
            // Missing in a COMPLETE SCM enumeration != a known
            // installed service whose status could not be read.
            SetBlocked("service", name, unreadableServices.Contains(name)
                ? "service status unreadable" : "not installed");
            return (2, default, default);
        }

        bool statusRunning = status == ServiceControllerStatus.Running;
        bool windowsOwned = !(!state.Managed && (!statusRunning || !quietEnough)) && IsWindowsOwnedServiceEntry(name);
        if (RustNativeCore.TryEvaluateServicePreControllerGate(
                state.Managed, state.Sleeping, statusRunning, quietEnough, windowsOwned, out int preGate))
        {
            if (preGate == RustNativeCore.SvcPreResetObservation)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (preGate == RustNativeCore.SvcPreBlockUntrustedOwned)
            {
                SetBlocked("service", name, "cesta spravované služby se změnila; ruční obnova nutná, AI záznam zachován");
                return (2, default, default);
            }
            if (preGate == RustNativeCore.SvcPreBlockUntrustedUnowned)
            {
                SetBlocked("service", name, "není potvrzená Windows/System32 komponenta");
                return (2, default, default);
            }
        }
        else
        {
            if (!state.Managed && status != ServiceControllerStatus.Running)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (!state.Managed && !quietEnough)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (!windowsOwned)
            {
                SetBlocked("service", name, state.Managed && state.Sleeping
                    ? "cesta spravované služby se změnila; ruční obnova nutná, AI záznam zachován"
                    : "není potvrzená Windows/System32 komponenta");
                return (2, default, default);
            }
        }
        return (0, status, statusRunning);
    }

    private (int Flow, double? QuietBaselineLoad, int QuietBaselineCount, AiSystemRuntimeItemState State, double BaselineLoad) ObserveServiceCandidate(AiSystemRuntimeConfig config, double? quietBaselineLoad, int quietBaselineCount, string name, AiSystemRuntimeItemState state)
    {
        DateTime observationNow = DateTime.UtcNow;
        DateTime observed = AiMaintenanceOpportunityPolicy.CandidateObservationStart(
            observationNow, _quietEpochStartUtc ?? observationNow,
            state.ObservationSinceUtc, config.ObservationSeconds, "service", state);
        state = state with { ObservationSinceUtc = observed, BlockedReason = string.Empty };
        _items[Key("service", name)] = state;
        if (observationNow - observed < TimeSpan.FromSeconds(AiMaintenanceOpportunityPolicy.CandidateObservationSeconds(
            config.ObservationSeconds, "service", state, observationNow)))
            return (2, quietBaselineLoad, quietBaselineCount, state, default);
        if (_maintenanceMutationCommitted)
            return (2, quietBaselineLoad, quietBaselineCount, state, default);

        // Restore paths can clear the queue between candidates.
        int quietSampleCount = _quietLoadSamples.Count;
        if (quietBaselineLoad is null || quietBaselineCount != quietSampleCount)
        {
            quietBaselineLoad = AiBackgroundPerformancePolicy.MedianLoad(_quietLoadSamples);
            quietBaselineCount = quietSampleCount;
        }
        double baselineLoad = quietBaselineLoad.Value;
        bool baselineStable = RustNativeCore.TryIsServiceBaselineStable(baselineLoad, out bool nativeStable)
            ? nativeStable
            : double.IsFinite(baselineLoad) && baselineLoad >= 0.75;
        if (!baselineStable)
        {
            SetBlocked("service", name, "baseline výkonu není dostatečně stabilní");
            return (2, quietBaselineLoad, quietBaselineCount, state, default);
        }
        return (0, quietBaselineLoad, quietBaselineCount, state, baselineLoad);
    }
}

