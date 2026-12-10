using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class SelectedFixerChecksService
{

    internal static string RunPolicySmokePhase2(Result[] examples)
    {
        var xboxStore = ResolveRepairRoute(examples[0] with
        {
            ActionUri = "ms-windows-store://pdp/?productid=9MWPM2CQNLHN",
            ActionLabel = "Otevřít Gaming Services ve Store"
        });
        var nvidiaRepair = ResolveRepairRoute(examples[2] with
        {
            ActionUri = "ms-settings:appsfeatures-app?NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj",
            ActionLabel = "Otevřít opravu NVIDIA Control Panel"
        });
        var bluetoothDriver = ResolveRepairRoute(examples[1] with { Attention = true });
        var search = ResolveRepairRoute(examples[3]);
        var searchDisabled = ResolveRepairRoute(CheckWindowsSearchState("Disabled"));
        var searchStopped = ResolveRepairRoute(CheckWindowsSearchState("Stopped"));
        var searchRunning = ResolveRepairRoute(CheckWindowsSearchState("Running"));
        var searchUnknown = ResolveRepairRoute(CheckWindowsSearchState("Unknown"));
        if (!IsAllowedRepairUri(xboxStore.Uri) || !IsAllowedRepairUri(nvidiaRepair.Uri) ||
            bluetoothDriver.Uri != "devmgmt.msc" || search.Uri != "ms-settings:search" ||
            searchDisabled.Uri != "services.msc" || searchStopped.Uri != "services.msc" ||
            searchRunning.Uri != "indexing-options" || searchUnknown.Uri != "ms-settings:search" ||
            !IsAllowedRepairUri(searchDisabled.Uri) || !IsAllowedRepairUri(searchRunning.Uri) ||
            IsAllowedRepairUri("https://example.invalid/") || IsAllowedRepairUri("powershell.exe"))
            throw new InvalidOperationException("Official repair routing policy regressed.");
        return "SELECTED_FIXER_CHECKS_POLICY_SMOKE_OK checks=4 noAutofix=true optionalPackagesNotFault=true officialRepairLinks=true noServiceWrites=true";
    }
}
