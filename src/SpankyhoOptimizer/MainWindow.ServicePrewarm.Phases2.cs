using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task PrewarmVirtualTweakPipelineAsyncPhase()
    {
        // Start the tiny persisted Components profile hydrate on a worker immediately after
        // first render so first Components navigation only hits the in-memory cache.
        var profileWarmTask = Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _ = UserFeatureProfileService.Load();
            LogService.Info("performance", $"COMPONENT_PROFILE_PREWARM ms={sw.ElapsedMilliseconds}");
        });

        // Keep the latency-critical virtual tweak path together. Power/common controls have
        // their own delayed stages and must not extend this startup scope by ~1 second.
        await PrewarmVirtualTweakResourcesEarlyAsync().ConfigureAwait(false);
        if (!CanCommitOverviewPrewarm(_virtualTweakResourcesPrewarmed,
                _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        await PrewarmActionButtonFactoriesEarlyAsync().ConfigureAwait(false);
        // An aborted/rejected action-button stage may leave Overview active;
        // do not queue more expensive UI factory work unless BOTH prerequisite
        // prewarm sets really finished. Preserve their on-demand fallbacks.
        if (!CanContinueOverviewPrewarm(_virtualTweakResourcesPrewarmed,
                _actionButtonFactoriesPrewarmed, _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        await PrewarmVirtualControlFactoriesAfterFirstRenderAsync().ConfigureAwait(false);
        if (!CanCommitOverviewPrewarm(_virtualControlFactoriesPrewarmed,
                _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        // Driver row/shell factories are optional and unrelated to System
        // navigation. Do not charge their 9+6+4ms UI work to the awaited
        // virtual-tweak pipeline: strict first-System navigation follows it.
        // Let them warm later only if the user remains on Overview.
        SafeTaskService.Forget(
            PrewarmDriverUiFactoryAfterFirstRenderAsync(),
            "prewarm", "Optional driver UI factory warmup");
        await profileWarmTask.ConfigureAwait(false);
    }
}

