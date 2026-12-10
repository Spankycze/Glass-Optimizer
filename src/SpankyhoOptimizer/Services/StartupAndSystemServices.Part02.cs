using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    private static async Task<IReadOnlyList<StartupEntry>> LoadAsync(bool forceTaskSchedulerRefresh, int generation)
    {
        var (result, localMs, taskMs, perf) = await LoadStartupLocalPhaseAsync(forceTaskSchedulerRefresh);
        var (final, finalizeMs) = FinalizeStartupInventoryPhase(result);
        if (PublishStartupInventoryPhase(final, generation)) return final;
        LogService.Info("startup", $"STARTUP_INVENTORY_OK total={final.Length} registry={final.Count(x => x.SourceKind == "Registry")} folders={final.Count(x => x.SourceKind == "StartupFolder")} tasks={final.Count(x => x.SourceKind == "ScheduledTask")}");
        LogService.Info("performance", $"STARTUP_INVENTORY_PHASE localMs={localMs} taskMs={taskMs} finalizeMs={finalizeMs} totalMs={perf.ElapsedMilliseconds}");
        return final;
    }


}
