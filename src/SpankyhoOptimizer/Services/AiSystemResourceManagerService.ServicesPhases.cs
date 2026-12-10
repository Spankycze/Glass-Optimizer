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

    private List<string>? CollectFastRecoveryServiceCandidates(bool quietEnough, bool fullDiscovery, bool fastRecoveryOnly)
    {
        List<string>? recoveryCandidates = null;
        if (fastRecoveryOnly)
        {
            // The foreground fast cycle cannot start a service trial.
            // Observe live only AI-owned, sleeping or write-ahead-pending
            // services, plus independent Wi-Fi/print usage demand sensors.
            for (int i = 0; i < ServiceAllowlist.Length; i++)
            {
                // An absent row cannot own a Windows change. In particular,
                // never CREATE 33 inert journal rows just to skip them here.
                // Static precomputed keys also avoid per-tick string churn.
                string key = ServiceAllowlistKeys[i];
                if (!_items.TryGetValue(key, out AiSystemRuntimeItemState? state))
                    continue;
                if (AiMaintenanceSchedulingPolicy.NeedsFastServiceRuntimeRead(
                        quietEnough, fullDiscovery, state))
                {
                    (recoveryCandidates ??= new List<string>(4)).Add(ServiceAllowlist[i]);
                }
                else
                {
                    AiSystemRuntimeItemState suspended =
                        AiMaintenanceSchedulingPolicy.SuspendUnownedServiceObservation(state);
                    if (!ReferenceEquals(suspended, state))
                        _items[key] = suspended;
                }
            }
        }
        return recoveryCandidates;
    }

    private (int[]? ServiceOrder, string[]? InstalledServiceCandidates) ComputeServiceOrder(bool fastRecoveryOnly, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates)
    {
        int[]? serviceOrder = null;
        string[]? installedServiceCandidates = null;
        if (!fastRecoveryOnly)
        {
            // Use the SCM snapshot ALREADY read for this tick instead of
            // retrying obsolete/optional services which are not registered.
            // The full source list and old journal remain for recovery.
            installedServiceCandidates = WindowsComponentCatalogPolicy.PresentInSnapshot(
                ServiceAllowlist,
                new HashSet<string>(serviceStates.Keys, StringComparer.OrdinalIgnoreCase),
                "service", Environment.OSVersion.Version.Build);
            int serviceStart = _serviceCandidateCursor;
            _serviceCandidateCursor = AiMaintenanceCandidatePolicy.NextCursor(
                serviceStart, installedServiceCandidates.Length);
            serviceOrder = AiMaintenanceOpportunityPolicy.OrderedIndices(
                "service", installedServiceCandidates, serviceStart, _items, DateTime.UtcNow);
        }
        return (serviceOrder, installedServiceCandidates);
    }
}

