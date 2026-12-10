using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchDiagnosticsAsync(string[] cli)
    {
        if (HasArg(cli, "--windows-default-guard-smoke"))
            return RunWindowsDefaultGuardSmoke(cli);

        if (HasArg(cli, "--github-integration-smoke"))
            return await RunGithubIntegrationSmokeAsync(cli);
        if (HasArg(cli, "--refresh-github-sources") || HasArg(cli, "--probe-github-sources"))
            return await RunRefreshGithubSourcesAsync(cli);

        if (HasArg(cli, "--tray-glass-smoke"))
            return RunTrayGlassSmoke(cli);

        if (HasArg(cli, "--tray-render-capture"))
            return RunTrayRenderCapture(cli);

        if (HasArg(cli, "--release-service-policy-smoke"))
            return RunReleaseServicePolicySmoke(cli);

        if (HasArg(cli, "--release-service-smoke"))
            return await RunReleaseServiceSmokeAsync(cli);

        if (HasArg(cli, "--crashloop-guard-smoke"))
            return RunCrashloopGuardSmoke(cli);

        if (HasArg(cli, "--crash-dump-smoke"))
            return RunCrashDumpSmoke(cli);

        if (HasArg(cli, "--hardware-identity-smoke"))
            return await RunHardwareIdentitySmokeAsync(cli);


        if (HasArg(cli, "--provider-degradation-smoke"))
            return RunProviderDegradationSmoke(cli);

        // Pure in-memory cache-flight lifetime regression. Unlike the GPU
        // detection smoke this does not read/write/invalidate the machine cache.
        if (HasArg(cli, "--gpu-persistent-flight-smoke"))
            return RunGpuPersistentFlightSmoke(cli);

        if (HasArg(cli, "--gpu-detection-smoke"))
            return await RunGpuDetectionSmokeAsync(cli);

        if (HasArg(cli, "--gpu-driver-smoke"))
            return await RunGpuDriverSmokeAsync(cli);

        if (HasArg(cli, "--single-instance-smoke"))
            return await RunSingleInstanceSmokeAsync(cli);

        if (HasArg(cli, "--ai-cloud-auth-epoch-smoke"))
            return await RunAiCloudAuthEpochSmokeAsync(cli);

        if (HasArg(cli, "--tweak-drift-incomplete-smoke"))
            return RunTweakDriftIncompleteSmoke(cli);

        if (HasArg(cli, "--google-signout-persistence-smoke"))
            return RunGoogleSignoutPersistenceSmoke(cli);

        if (HasArg(cli, "--data-root-cleanup-safety-smoke"))
            return RunDataRootCleanupSafetySmoke(cli);

        if (HasArg(cli, "--tweak-partial-restore-history-smoke"))
            return RunTweakPartialRestoreHistorySmoke(cli);

        if (HasArg(cli, "--log-tail-boundary-smoke"))
            return await RunLogTailBoundarySmokeAsync(cli);

        if (HasArg(cli, "--wallpaper-transaction-smoke"))
            return RunWallpaperTransactionSmoke(cli);

        if (HasArg(cli, "--user-feature-fail-closed-smoke"))
            return RunUserFeatureFailClosedSmoke(cli);

        if (HasArg(cli, "--safe-preset-fail-closed-smoke"))
            return RunSafePresetFailClosedSmoke(cli);

        if (HasArg(cli, "--upstream-snapshot-recovery-smoke"))
            return RunUpstreamSnapshotRecoverySmoke(cli);

        if (HasArg(cli, "--feature-profile-migration-smoke"))
            return RunFeatureProfileMigrationSmoke(cli);

        if (HasArg(cli, "--json-quarantine-preservation-smoke"))
            return RunJsonQuarantinePreservationSmoke(cli);

        if (HasArg(cli, "--storage-temperature-generation-smoke"))
            return await RunStorageTemperatureGenerationSmokeAsync2(cli);

        if (HasArg(cli, "--community-cursor-atomic-smoke"))
            return RunCommunityCursorAtomicSmoke2(cli);

        return false;
    }
}
