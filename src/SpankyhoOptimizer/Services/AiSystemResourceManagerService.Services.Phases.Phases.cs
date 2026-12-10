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

    private void ObserveOptionalFeatureServicePhasePhase(AiOptionalWindowsFeature feature, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, AiPrinterEvidenceState printState, string id, AiSystemRuntimeItemState entry, DateTime observedAt, AiOptionalFeatureObservation next, bool automaticallyEligible, bool newlyActivated, bool deviceProbe, bool longStopped, string reason)
    {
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
}
