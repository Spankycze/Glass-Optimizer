using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{
    private static async Task<RepairDiagnostic> CheckBadTweaksAsync(CancellationToken token)
    {
        var issues = new List<string>();
        // A probe that could not answer is not a clean result. Every provider
        // below records its name here instead of swallowing the failure, so an
        // unavailable source yields "Unknown" rather than a false "Clean".
        var unverifiable = new List<string>();

        // Start independent read-only providers once, while evaluating cheap
        // registry flags. They overlap WMI, BCD, netsh and TaskScheduler COM
        // latency rather than serially waiting between queries.
        var bindingProbe = Task.Run(() => GetDisabledActiveNetworkBindings(token), token);
        var bcdProbe = BcdEditStateService.GetCurrentAsync(token);
        var transitionProbe = NetworkTransitionStateService.GetAsync(token);
        var maintenanceProbe = new TaskSchedulerService().GetBasicAsync(false, token);
        // Overlap independent memory-state probes with the registry/service inventory.
        // Both tasks are observed below even when a provider is unavailable.
        var compressionProbe = WindowsActions.GetMemoryCompressionAsync(token);
        var memoryProbe = MemoryStateService.ReadAsync(token);

        await EvaluateBadTweaksProbesAsync(token, issues, bindingProbe, bcdProbe);

        (var registry, var responsiveness, var hasHung, var hasWaitApp, var hasWaitSvc, var splitRaw, var ramKb, var splitIntValue, var memoryProbeOk, var hung, var waitApp, var waitSvc, var hasSplitInt) = await ReadBadTweaksRegistryValuesAsync(token, issues, unverifiable, memoryProbe);

        await EvaluateBadTweaksAsync(token, issues, unverifiable, compressionProbe, registry, responsiveness, hasHung, hasWaitApp, hasWaitSvc, splitRaw, ramKb, splitIntValue, memoryProbeOk, hung, waitApp, waitSvc, hasSplitInt);

        await ReadBadTweaksFinalStatesAsync(token, issues, unverifiable, transitionProbe, maintenanceProbe);

        bool healthy = issues.Count == 0 && unverifiable.Count == 0;
        string actual = issues.Count > 0 ? string.Join(" • ", issues) :
            unverifiable.Count > 0 ? "Nepodařilo se ověřit: " + string.Join(" • ", unverifiable) :
            "Bez nalezeného driftu";
        string status = healthy ? "Clean" : issues.Count > 0 ? "Needs repair" : "Unknown";
        if (RustNativeCore.TryRepairClassifyScanStatus(issues.Count, unverifiable.Count, out int nativeStatus))
        {
            status = nativeStatus switch
            {
                RustNativeCore.RepairScanStatusClean => "Clean",
                RustNativeCore.RepairScanStatusNeedsRepair => "Needs repair",
                _ => "Unknown"
            };
        }
        return new("Škodlivé / zastaralé úpravy", status, healthy,
            healthy ? "Nebyl nalezen tweak, který by zbytečně omezoval výkon nebo síť." : actual,
            "Výchozí bezpečné hodnoty bez agresivních override", actual);
    }


    // The Windows Service Control Manager already has a trusted native wrapper.
    // Read back every change instead of relying on localized sc.exe output.


}
