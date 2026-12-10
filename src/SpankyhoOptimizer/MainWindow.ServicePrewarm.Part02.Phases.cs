using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunVirtualResourcePrewarmSmokeAsyncPhase()
    {
        if (_virtualTweakResourcesPrewarmed || _virtualControlFactoriesPrewarmed)
            throw new System.InvalidOperationException("Virtual resources/factories were eagerly prewarmed during startup.");

        var onDemandWarm = System.Diagnostics.Stopwatch.StartNew();
        await PrewarmVirtualTweakPipelineAsync();
        long prewarmReadyMs = onDemandWarm.ElapsedMilliseconds;
        if (!_virtualTweakResourcesPrewarmed)
            throw new System.InvalidOperationException("On-demand virtual resource warmup did not complete.");
        if (!_virtualControlFactoriesPrewarmed)
            throw new System.InvalidOperationException("On-demand virtual control factory warmup did not complete.");
        if (!_actionButtonFactoriesPrewarmed)
            throw new System.InvalidOperationException("On-demand action button factory warmup did not complete.");
        if (!ReferenceEquals(SectionIconSource("gpu"), SectionIconSource("gpu")) ||
            !ReferenceEquals(SectionIconSource("drivers"), SectionIconSource("drivers")))
            throw new System.InvalidOperationException("Hardware icon source cache did not reuse warmed SVG sources.");

        InvalidateSystemPageCache();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("system");
        sw.Stop();
        long renderMs = sw.ElapsedMilliseconds;
        if (renderMs > 25)
            throw new System.InvalidOperationException($"Prewarmed System render-first foreground too slow: {renderMs} ms.");

        for (int i = 0; i < 80 && _systemPageCache == null; i++)
            await Task.Delay(25);
        if (_systemPageCache == null || _systemVirtualRowsCache == null)
            throw new System.InvalidOperationException("Prewarmed System deferred root did not materialize.");
        if (_systemDeferredDispatchTurns != 1)
            throw new System.InvalidOperationException(
                $"Prewarmed System deferred materialization used {_systemDeferredDispatchTurns} dispatcher turns; expected one.");
        if (_systemDeferredAtRootBuild < 20)
            throw new System.InvalidOperationException($"Prewarmed System deferred too little work: {_systemDeferredAtRootBuild} groups.");

        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        int remaining = GetDeferredVirtualGroupCount("system");
        if (remaining != 0)
            throw new System.InvalidOperationException($"Prewarmed System deferred groups incomplete: {remaining} remaining.");

        LogService.Info("performance",
            $"VIRTUAL_RESOURCE_PREWARM_SMOKE_OK prewarmReadyMs={prewarmReadyMs} systemRenderMs={renderMs} deferredAtRoot={_systemDeferredAtRootBuild} deferredRemaining={remaining} deferredTurns={_systemDeferredDispatchTurns}");
    }
}
