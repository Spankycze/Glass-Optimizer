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

    private (bool FastRecoveryOnly, List<string>? RecoveryCandidates, HashSet<string> UnreadableServices, IReadOnlyDictionary<string, ServiceControllerStatus> ServiceStates) EvaluateServicesSetupPhase(bool quietEnough, bool fullDiscovery)
    {
        bool fastRecoveryOnly = !quietEnough && !fullDiscovery;
        var recoveryCandidates = CollectFastRecoveryServiceCandidates(quietEnough, fullDiscovery, fastRecoveryOnly);
        var unreadableServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates =
            fastRecoveryOnly
                ? GetFastServiceStatusSnapshot(recoveryCandidates, unreadableServices)
                : GetServiceStatusSnapshot(unreadableServices);
        return (fastRecoveryOnly, recoveryCandidates, unreadableServices, serviceStates);
    }

    private sealed class AiPrinterEvidenceState
    {
        internal AiPrinterQueueEvidence Evidence { get; set; }
        internal bool Read { get; set; }
    }

    private void ObserveOptionalFeatureServicePhase(AiOptionalWindowsFeature feature, ServiceControllerStatus status, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, AiPrinterEvidenceState printState)
    {
        string id = feature.ServiceName;
        AiSystemRuntimeItemState entry = GetState("service", id);
        if (entry.Managed) return;
        AiOptionalFeatureObservation? previous =
            entry.FeatureFirstObservedUtc is DateTime first &&
            entry.FeatureLastObservedUtc is DateTime last &&
            entry.FeatureObservedRunning is bool previousRunning
                ? new(first, last, entry.FeatureObservationSamples, previousRunning)
                : null;
        // A paused or transitioning service is NOT an inactivity sample.
        // Treat every non-stopped state as potentially needed; it must
        // break any accumulated long-idle observation window.
        bool running = status != ServiceControllerStatus.Stopped;
        DateTime observedAt = DateTime.UtcNow;
        AiOptionalFeatureObservation next =
            AiOptionalFeatureObservationPolicy.Next(previous, observedAt, running);
        bool automaticallyEligible = AutomaticServiceCandidates.Contains(id);
        // Count both a completed restart and its StartPending edge.
        // Otherwise a rapid Stopped->StartPending->Running transition
        // could consume the only stopped observation without ever
        // recording actual OS/application demand.
        bool newlyActivated = automaticallyEligible &&
            AiOptionalFeatureObservationPolicy.WasRecentlyStarted(
                previous, status, observedAt);
        bool deviceProbe = id.Equals("WlanSvc", StringComparison.OrdinalIgnoreCase) ||
            feature.Area == "Tiskárny";
        bool deviceProbeDue = deviceProbe &&
            AiOptionalFeatureProbeCadencePolicy.Due(entry.FeatureLastUsageProbeUtc, observedAt);
        // A confirmed Wi-Fi connection or queued print job must be seen
        // within minutes, even during a ten-minute unchanged-state epoch.
        if (!AiOptionalFeatureProbeCadencePolicy.MustRefresh(previous, next, deviceProbeDue))
            return;
        bool longStopped = AiOptionalFeatureObservationPolicy.HasLongStoppedObservation(
            next, observedAt);
        string reason = AiOptionalWindowsFeatureCatalog.ObservationReason(feature, status);
        AiOptionalFeatureUsage observedUsage = newlyActivated
            ? AiOptionalFeatureUsage.InUse : AiOptionalFeatureUsage.Unknown;
        if (newlyActivated)
            reason += "; AI: právě spuštěná služba; nový pokus odložen";
        if (id.Equals("WlanSvc", StringComparison.OrdinalIgnoreCase))
        {
            AiOptionalFeatureUsage wifiEvidence = AiOptionalWirelessUsageProbe.Read();
            observedUsage = newlyActivated
                ? AiOptionalFeatureUsage.InUse : wifiEvidence;
            reason += "; " + AiOptionalWirelessUsageProbe.Describe(observedUsage);
        }
        if (feature.Area == "Tiskárny")
        {
            if (!printState.Read)
            {
                printState.Read = true;
                bool spoolerRunning = serviceStates.TryGetValue("Spooler", out var spooler) &&
                    spooler == ServiceControllerStatus.Running;
                printState.Evidence = AiOptionalPrinterUsageProbe.Read(spoolerRunning);
            }
            AiOptionalFeatureUsage printerEvidence =
                AiOptionalPrinterUsageProbe.Classify(printState.Evidence);
            observedUsage = newlyActivated
                ? AiOptionalFeatureUsage.InUse : printerEvidence;
            reason += "; " + AiOptionalPrinterUsageProbe.Describe(printState.Evidence);
        }
        DateTime? lastConfirmedUse = AiOptionalFeatureRecentUsePolicy.LastConfirmedUse(
            entry.FeatureLastConfirmedUseUtc, observedUsage, observedAt);
        AiOptionalFeatureUsage effectiveUsage = AiOptionalFeatureRecentUsePolicy.Effective(
            observedUsage, lastConfirmedUse, observedAt);
        if (effectiveUsage == AiOptionalFeatureUsage.InUse &&
            observedUsage != AiOptionalFeatureUsage.InUse)
            reason += "; potvrzené využití v posledních 24 h; vyžaduje zachování";
        if (longStopped)
            reason += "; 6 h bez běhu při kontrolních vzorcích (mezi nimi neověřeno)";
        _items[Key("service", id)] = entry with
        {
            BlockedReason = automaticallyEligible ? entry.BlockedReason : reason,
            FeatureFirstObservedUtc = next.FirstUtc,
            FeatureLastObservedUtc = next.LastUtc,
            FeatureObservationSamples = next.Samples,
            FeatureObservedRunning = next.WasRunning,
            FeatureObservedUsage = effectiveUsage,
            FeatureLastConfirmedUseUtc = lastConfirmedUse,
            FeatureLastUsageProbeUtc = deviceProbe ? observedAt : null
        };
    }

    private void EvaluateServicesObservePhase(IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, bool fastRecoveryOnly, AiPrinterEvidenceState printState)
    {
        // Observe approved candidates too: an observed Stopped->Running
        // transition is a real OS/app demand signal and vetoes a fresh A/B/A.
        // Previously they were excluded from the optional observation catalog.
        // The monitoring path never grants new service-stop permissions.
        foreach (string candidate in ServiceAllowlist)
        {
            if (serviceStates.TryGetValue(candidate, out ServiceControllerStatus current))
                ObserveOptionalFeatureServicePhase(new AiOptionalWindowsFeature(candidate, "AI kandidáti"), current, serviceStates, printState);
        }
        AiOptionalWindowsFeatureCatalog.ObserveRuntimeStates(
            serviceStates, AutomaticServiceCandidates, (feature, status) => ObserveOptionalFeatureServicePhase(feature, status, serviceStates, printState));
        AiOptionalPerUserWindowsFeatureCatalog.ObserveRuntimeStates(
            serviceStates, AutomaticServiceCandidates, (feature, status) => ObserveOptionalFeatureServicePhase(feature, status, serviceStates, printState));
        // User service instance IDs change between Windows logons. Remove only
        // abandoned read-only observations, never owned trials or rollback data.
        DateTime pruneNow = DateTime.UtcNow;
        // A narrow fast snapshot never means an optional per-user service
        // disappeared. Only the full SCM inventory may authorize pruning.
        if (!fastRecoveryOnly &&
            ShouldRunDeepScan(ref _lastPerUserObservationPruneUtc, pruneNow,
                AiOptionalPerUserObservationRetentionPolicy.CleanupInterval))
            AiOptionalPerUserObservationRetentionPolicy.Prune(_items, serviceStates, pruneNow);
    }

    private async Task<bool> EvaluateServicesLoopPhaseAsync(
        AiSystemRuntimeConfig config, bool quietEnough, bool fullDiscovery, AdaptivePowerRuntimeStatus? candidatePowerStatus, CancellationToken token,
        bool fastRecoveryOnly, List<string>? recoveryCandidates, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, HashSet<string> unreadableServices)
    {
        (var serviceOrder, var installedServiceCandidates) = ComputeServiceOrder(fastRecoveryOnly, serviceStates);
        int serviceCount = fastRecoveryOnly
            ? recoveryCandidates?.Count ?? 0 : installedServiceCandidates!.Length;
        double? quietBaselineLoad = null;
        int quietBaselineCount = -1;
        for (int offset = 0; offset < serviceCount; offset++)
        {
            (var itemFlow, quietBaselineLoad, quietBaselineCount) = await EvaluateServiceItemAsync(offset, fastRecoveryOnly, recoveryCandidates, serviceOrder, installedServiceCandidates, serviceStates, unreadableServices, quietBaselineLoad, quietBaselineCount, quietEnough, fullDiscovery, config, candidatePowerStatus, token).ConfigureAwait(false);
            if (itemFlow == 1) break;
            if (itemFlow == 2) continue;
            if (itemFlow == 3) return true;
        }
        return false;
    }
}

