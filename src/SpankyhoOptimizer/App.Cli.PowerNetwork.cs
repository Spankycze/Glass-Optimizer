using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchPowerNetworkAsync(string[] cli)
    {
        if (HasArg(cli, "--bad-tweak-repair-smoke"))
            return await RunBadTweakRepairSmokeAsync(cli);

        if (HasArg(cli, "--update-retention-smoke"))
            return RunUpdateRetentionSmoke(cli);

        if (HasArg(cli, "--startup-inventory-smoke"))
            return await RunStartupInventorySmokeAsync(cli);

        if (HasArg(cli, "--drift-watchdog-smoke"))
            return await RunDriftWatchdogSmokeAsync(cli);

        if (HasArg(cli, "--power-profile-smoke"))
            return await RunPowerProfileSmokeAsync(cli);

        if (HasArg(cli, "--power-registry-prewarm-smoke"))
            return await RunPowerRegistryPrewarmSmokeAsync(cli);

        if (HasArg(cli, "--power-plan-guard-smoke"))
            return await RunPowerPlanGuardSmokeAsync(cli);

        if (HasArg(cli, "--realtek-summary-smoke"))
            return await RunRealtekSummarySmokeAsync(cli);

        if (HasArg(cli, "--nic-capability-smoke"))
            return await RunNicCapabilitySmokeAsync(cli);

        if (HasArg(cli, "--nic-smoke"))
            return await RunNicSmokeAsync(cli);

        return false;
    }
}
