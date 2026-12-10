using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunSystemColdRenderSmokeAsyncPhase(bool resourcesWereCold, long navigationStartTs, long renderMs)
    {
        for (int i = 0; i < 80 && _systemPageCache == null; i++)
            await Task.Delay(25);
        if (_systemPageCache == null || _systemVirtualRowsCache == null)
            throw new System.InvalidOperationException("System cold render deferred root did not materialize.");
        int deferredTurns = _systemDeferredDispatchTurns;
        int expectedTurns = resourcesWereCold ? 2 : 1;
        if (deferredTurns != expectedTurns)
            throw new System.InvalidOperationException(
                $"System cold deferred materialization used {deferredTurns} dispatcher turns; expected {expectedTurns} (resourcesWereCold={resourcesWereCold}).");
        long deferredReadyMs = _systemDeferredReadyTimestamp == 0
            ? -1
            : (long)System.Diagnostics.Stopwatch.GetElapsedTime(navigationStartTs, _systemDeferredReadyTimestamp).TotalMilliseconds;
        int deferredAtRoot = _systemDeferredAtRootBuild;
        if (deferredAtRoot < 20)
            throw new System.InvalidOperationException($"System cold render deferred too little work: {deferredAtRoot} groups.");

        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        int remaining = GetDeferredVirtualGroupCount("system");
        if (remaining != 0)
            throw new System.InvalidOperationException($"System cold deferred groups incomplete: {remaining} remaining.");
        long groupsReadyMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(navigationStartTs).TotalMilliseconds;

        LogService.Info("performance",
            $"SYSTEM_COLD_RENDER_SMOKE_OK renderMs={renderMs} deferredAtRoot={deferredAtRoot} deferredRemaining={remaining} deferredReadyMs={deferredReadyMs} groupsReadyMs={groupsReadyMs} deferredTurns={deferredTurns}");
    }
}
