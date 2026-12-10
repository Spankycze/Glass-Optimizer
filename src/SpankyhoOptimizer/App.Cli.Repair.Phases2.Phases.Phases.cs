using System;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchRepairPhase1AsyncPhase(string[] cli)
    {
        if (HasArg(cli, "--repair-scan-parallel-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(95));
                await SystemRepairDiagnosticsService.RunParallelScanCacheSmokeAsync(cts.Token);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("REPAIR_SCAN_PARALLEL_SMOKE_FAIL", ex);
                Environment.Exit(100);
            }
            return true;
        }

        if (HasArg(cli, "--native-service-repair-smoke"))
        {
            try
            {
                SystemRepairDiagnosticsService.VerifyNativeServiceRepairReadOnly();
                NativeNetworkBindingRepairService.VerifyReadOnly();
                LogService.Info("performance", "NATIVE_SERVICE_REPAIR_SMOKE_OK service=MMCSS binding=MSFT_NetAdapterBindingSettingData selection=true methods=Enable/Disable writes=false");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("NATIVE_SERVICE_REPAIR_SMOKE_FAIL", ex); Environment.Exit(93); }
            return true;
        }
        return false;
    }
}
