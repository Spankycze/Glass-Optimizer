using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private static async Task<int> RunReleaseServiceSmokeBundleAsync()
    {
        static async Task RunAsync(string gate, Func<Task> action)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await action();
            sw.Stop();
            LogService.Info("release-smoke", $"{gate}_OK ms={sw.ElapsedMilliseconds}");
        }

        try
        {
            await RunMachineStableMemoryCacheSmokeGateAsync();

            await RunHardwareIdentitySmokeGateAsync();

            await RunServiceRecommendedFastReadSmokeGateAsync();

            await RunStorageProbeSmokeGateAsync();

            await RunStorageTemperatureStaleCacheSmokeGateAsync();

            await RunWriteAheadTransactionSmokeGateAsync();

            await RunWorkerIpcOutputPathSmokeGateAsync();

            await RunWorkerIpcCleanupSmokeGateAsync();

            await RunUpdateRetentionSmokeGateAsync();

            await RunStartupInventorySmokeGateAsync();

            await RunTweakDriftWatchdogSmokeGateAsync();

            await RunWindowsBuildRevalidationSmokeGateAsync();

            await RunNicCapabilitySmokeGateAsync();

            await RunNetworkTransitionSingleflightSmokeGateAsync();

            await RunAiCloudUploadDedupSmokeGateAsync();
            await RunUserScopedCacheClockSkewSmokeGateAsync();
            await RunMemoryCompressionCacheSmokeGateAsync();

            await RunMemoryNativeStateSmokeGateAsync();

            await RunHardwareMemoryTrimCacheSmokeGateAsync();

            await RunGhostUsbCacheSmokeGateAsync();

            await RunUsbSelectiveSuspendSmokeGateAsync();

            await RunFirewallStateCacheSmokeGateAsync();

            await RunAuthenticodeNativeSmokeGateAsync();

            await RunAiRuntimeHardeningSmokeGateAsync();

            await RunStartupWarmApplySmokeGateAsync();

            await RunSpicetifyStatusSmokeGateAsync();

            await RunProviderDegradationSmokeGateAsync();

            await RunOptimizationAdvisorSmokeGateAsync();

            await RunDnsBenchmarkSmokeGateAsync();

            await RunDataRootRecognitionSmokeGateAsync();

            await RunFanAgentJsonContextSmokeGateAsync();
            await RunHardwareTelemetryReadCacheSmokeGateAsync();
            await RunHardwareBridgeMutexThreadAffinitySmokeGateAsync();
            await RunHardwareBridgeMutexCancelSmokeGateAsync();
            await RunHardwareBridgeDirectoryReuseSmokeGateAsync();
            await RunFanTickPhaseMetricsSmokeGateAsync();

            await RunFanTrayDedupSmokeGateAsync();

            // Managed zrcadlo rustové náběhové rampy: tabulka se udržuje ručně na
            // obou stranách, proto musí být součástí brány, ne jen ruční sondy.
            await RunAsync("ADAPTIVE_RAMP_TARGETS_SMOKE", () =>
            {
                LogService.Info("release-smoke",
                    AdaptivePowerRuntimeService.RunAdaptiveRampTargetsSmoke());
                return Task.CompletedTask;
            });

            // Passive RuntimeHost resource sampler was removed. This bundle
            // still verifies the functional services and their safe readbacks.
            LogService.Info("release-smoke", "RELEASE_SERVICE_SMOKE_BUNDLE_OK count=30");
            return 0;
        }
        catch (Exception ex)
        {
            LogService.Error("release-smoke", "RELEASE_SERVICE_SMOKE_BUNDLE_FAIL", ex);
            return 72;
        }
    }

    private static bool HasArg(string[] args, string value) =>
        Array.Exists(args, x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));

    private static async Task RunBackendSmokeAsync(string name, int failureCode,
        Func<System.Threading.CancellationToken, Task<string>> action)
    {
        try
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(2));
            string result = await action(cts.Token);
            LogService.Info(name + "_SMOKE_OK | " + result.Replace(Environment.NewLine, " | "));
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            LogService.Error(name + "_SMOKE_FAIL", ex);
            Environment.Exit(failureCode);
        }
    }
}
