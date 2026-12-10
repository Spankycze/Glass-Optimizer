using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private static async Task RunMemoryNativeStateSmokeGateAsync()
    {
        await RunSmokeGateAsync("MEMORY_NATIVE_STATE_SMOKE", async () =>
        {
            LogService.Info("performance", MemoryStateService.RunSnapshotReadBenchmark());
            await MemoryStateService.RunWarmFirstPaintSmokeAsync();
        });
    }

    private static async Task RunHardwareMemoryTrimCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_MEMORY_TRIM_CACHE_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            await HardwareSnapshotService.RunMemoryTrimPersistentCacheSmokeAsync(cts.Token);
        });
    }

    private static async Task RunGhostUsbCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("GHOST_USB_CACHE_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            await GhostUsbService.RunPersistentCacheSmokeAsync(cts.Token);
        });
    }

    private static async Task RunUsbSelectiveSuspendSmokeGateAsync()
    {
        await RunSmokeGateAsync("USB_SELECTIVE_SUSPEND_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            bool? before = await WindowsActions.GetUsbSelectiveSuspendDisabledAsync(cts.Token);
            if (!before.HasValue)
                throw new InvalidOperationException("USB Selective Suspend AC state could not be read.");
            // Release smoke must never write a live power plan, even with
            // an unchanged value. Confirm repeated native read-back only.
            bool? after = await WindowsActions.GetUsbSelectiveSuspendDisabledAsync(cts.Token);
            if (after != before)
                throw new InvalidOperationException($"USB Selective Suspend read-only readback mismatch: before={before} after={after}.");
            LogService.Info("release-smoke", $"USB_SELECTIVE_SUSPEND_STATE disabled={after.Value} readOnly=true");
        });
    }

    private static async Task RunFirewallStateCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("FIREWALL_STATE_CACHE_SMOKE", () =>
        {
            FirewallStateService.RunPersistentCacheSmoke();
            return Task.CompletedTask;
        });
    }

    private static async Task RunAuthenticodeNativeSmokeGateAsync()
    {
        await RunSmokeGateAsync("AUTHENTICODE_NATIVE_SMOKE", () =>
        {
            _ = AuthenticodeVerifier.RunSmoke();
            return Task.CompletedTask;
        });
    }

    private static async Task RunAiRuntimeHardeningSmokeGateAsync()
    {
        await RunSmokeGateAsync("AI_RUNTIME_HARDENING_SMOKE", RunAiRuntimeHardeningSmokeCoreAsync);
    }

    private static async Task RunStartupWarmApplySmokeGateAsync()
    {
        await RunSmokeGateAsync("STARTUP_WARM_APPLY_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
            string result = await ApplyProfileSmokeService.RunStartupWarmApplyAsync(cts.Token);
            LogService.Info("release-smoke", "STARTUP_WARM_APPLY_SMOKE_OK | " + result);
        });
    }

    private static async Task RunSpicetifyStatusSmokeGateAsync()
    {
        await RunSmokeGateAsync("SPICETIFY_STATUS_SMOKE", RunSpicetifyStatusSmokeCoreAsync);
    }

    private static async Task RunProviderDegradationSmokeGateAsync()
    {
        await RunSmokeGateAsync("PROVIDER_DEGRADATION_SMOKE", () =>
        {
            var mem = CatalogService.GetTweaks("memory").First(x => x.Id.Equals("mem.compression", StringComparison.OrdinalIgnoreCase));
            var caps = new WindowsCapabilitySnapshot(Environment.OSVersion.Version.Build, "smoke", true, false, true, true, true, new[] { "PS_MMAgent" });
            var check = TweakCompatibilityService.CheckStatic(mem, caps);
            if (check.Supported)
                throw new InvalidOperationException("Provider degradation smoke expected Unsupported.");
            return Task.CompletedTask;
        });
    }

    private static async Task RunOptimizationAdvisorSmokeGateAsync()
    {
        await RunSmokeGateAsync("OPTIMIZATION_ADVISOR_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(35));
            await OptimizationAdvisorSmokeService.RunAsync(cts.Token);
        });
    }

    private static async Task RunDnsBenchmarkSmokeGateAsync()
    {
        await RunSmokeGateAsync("DNS_BENCHMARK_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(25));
            var results = await DnsBenchmarkService.RunSmokeAsync(cts.Token);
            var alive = results.Where(x => x.IsAlive).ToArray();
            if (results.Count < 8)
                throw new InvalidOperationException($"DNS benchmark returned too few smoke resolvers: {results.Count}.");
            if (alive.Length == 0)
            {
                // The test machine may explicitly deny direct port-53
                // sockets while ordinary OS name resolution still works.
                // Never change its DNS/firewall just to pass a release.
                // Only a NATIVE AccessDenied verdict, not timeout or a
                // resolver regression, permits an honest Unsupported.
                bool blockedByHostPolicy = false;
                try
                {
                    using var check = new System.Net.Sockets.TcpClient();
                    using var deadline = new System.Threading.CancellationTokenSource(
                        TimeSpan.FromSeconds(2));
                    await check.ConnectAsync(System.Net.IPAddress.Parse("1.1.1.1"),
                        53, deadline.Token);
                }
                catch (System.Net.Sockets.SocketException ex)
                    when (ex.SocketErrorCode ==
                        System.Net.Sockets.SocketError.AccessDenied)
                {
                    blockedByHostPolicy = true;
                }
                catch (OperationCanceledException) { /* not an access-denied verdict */ }
                catch (System.Net.Sockets.SocketException) { /* not access denied */ }
                if (!blockedByHostPolicy)
                    throw new InvalidOperationException(
                        "DNS benchmark received no resolver responses without confirmed host access denial.");
                LogService.Info("release-smoke",
                    $"DNS_BENCHMARK_SMOKE_UNSUPPORTED reason=host-denies-public-tcp53 " +
                    $"catalog={results.Count} alive=0 resolver-performance-unverified=true");
            }
            else
            {
                if (alive.Any(x => x.AverageMs <= 0 || x.Successful <= 0))
                    throw new InvalidOperationException("DNS benchmark returned invalid latency data.");
                LogService.Info("release-smoke",
                    $"DNS_BENCHMARK_SMOKE_OK total={results.Count} alive={alive.Length} best={alive[0].Name} avgMs={alive[0].AverageMs:0.0}");
            }
        });
    }

    private static async Task RunDataRootRecognitionSmokeGateAsync()
    {
        await RunSmokeGateAsync("DATA_ROOT_RECOGNITION_SMOKE", () =>
        {
            LogService.Info("release-smoke", DataRootCleanupService.RunRecognitionSmoke());
            // Pure synthetic denial/cancellation checks; no actual MMDevices
            // keys or saved audio ownership journal are touched by smoke.
            LogService.Info("release-smoke",
                AudioEnhancementsTweakService.RunPermissionFlowSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunFanAgentJsonContextSmokeGateAsync()
    {
        await RunSmokeGateAsync("FAN_AGENT_JSON_CONTEXT_SMOKE", () =>
        {
            LogService.Info("release-smoke",
                FanAgentJsonBenchmark.RunCompatibilityAndPerformanceSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunHardwareTelemetryReadCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_TELEMETRY_READ_CACHE_SMOKE", () =>
        {
            LogService.Info("release-smoke",
                HardwareTelemetrySnapshotReadCache.RunAtomicFreshnessSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunHardwareBridgeMutexThreadAffinitySmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_BRIDGE_MUTEX_THREAD_AFFINITY_SMOKE", () =>
        {
            LogService.Info("release-smoke",
                HardwareTelemetryBridgeService.RunBridgeMutexThreadAffinitySmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunHardwareBridgeMutexCancelSmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_BRIDGE_MUTEX_CANCEL_SMOKE", () =>
        {
            LogService.Info("release-smoke",
                HardwareTelemetryBridgeService.RunBridgeMutexCancellationSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunHardwareBridgeDirectoryReuseSmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_BRIDGE_DIRECTORY_REUSE_SMOKE", () =>
        {
            LogService.Info("release-smoke",
                HardwareTelemetryBridgeService.RunBridgeDirectoryHotpathSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunFanTickPhaseMetricsSmokeGateAsync()
    {
        await RunSmokeGateAsync("FAN_TICK_PHASE_METRICS_SMOKE", () =>
        {
            LogService.Info("release-smoke", FanAgentStageMetrics.RunPolicySmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunFanTrayDedupSmokeGateAsync()
    {
        await RunSmokeGateAsync("FAN_TRAY_DEDUP_SMOKE", () =>
        {
            LogService.Info("release-smoke", FanTrayIconService.RunNotificationDedupSmoke());
            LogService.Info("release-smoke", FanTrayIconService.RunHoverGdiResourceSmoke());
            LogService.Info("release-smoke", FanTrayIconService.RunHoverGlassOpacitySmoke());
            // Assert the native GDI handle count stabilizes after lazy
            // initialization, rather than merely allowing small growth.
            LogService.Info("release-smoke", FanTrayIconService.RunHoverGdiResourceSmoke(
                steadyState: true));
            LogService.Info("release-smoke", FanProfileService.RunTrayCompositionBenchmark());
            return Task.CompletedTask;
        });
    }
}

