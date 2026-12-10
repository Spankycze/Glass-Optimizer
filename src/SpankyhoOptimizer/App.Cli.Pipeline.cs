using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchPipelineAsync(string[] cli)
    {
        if (HasArg(cli, "--process-callback-smoke"))
            return await RunProcessCallbackSmokeAsync(cli);
        if (HasArg(cli, "--process-timeout-smoke"))
            return await RunProcessTimeoutSmokeAsync(cli);
        if (HasArg(cli, "--process-cancel-smoke"))
            return await RunProcessCancelSmokeAsync(cli);
        if (HasArg(cli, "--cache-cleanup-smoke"))
            return await RunCacheCleanupSmokeAsync(cli);

        if (HasArg(cli, "--apply-profile-smoke"))
            return await RunApplyProfileSmokeAsync(cli);

        if (HasArg(cli, "--preflight-warm-smoke"))
            return await RunPreflightWarmSmokeAsync(cli);

        if (HasArg(cli, "--startup-warm-apply-smoke"))
            return await RunStartupWarmApplySmokeAsync(cli);

        if (HasArg(cli, "--bcd-cache-smoke"))
            return await RunBcdCacheSmokeAsync(cli);

        if (HasArg(cli, "--bcd-persistent-read-smoke"))
            return await RunBcdPersistentReadSmokeAsync(cli);

        if (HasArg(cli, "--atomic-apply-smoke"))
            return await RunAtomicApplySmokeAsync(cli);
        if (HasArg(cli, "--native-perf-smoke"))
            return await RunNativePerfSmokeAsync(cli);
        if (HasArg(cli, "--update-smoke"))
            return await RunUpdateSmokeAsync(cli);

        if (HasArg(cli, "--recommended-detect-smoke"))
            return await RunRecommendedDetectSmokeAsync(cli);

        if (HasArg(cli, "--audit-smoke") || HasArg(cli, "--catalog-audit-smoke"))
            return await RunAuditSmokeAsync(cli);

        return false;
    }
}
