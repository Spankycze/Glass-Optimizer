using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CheckOverviewStatusStaleCasesAsyncPhase(OverviewStatusSmokeState state, OverviewSnapshot snapshot)
    {
            await OverviewSmokeCheckAsync(state, "cancelled-request-does-not-publish", async (refs, _) => {
                OverviewSmokeBuildCard(refs); using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), cancelled.Token); await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeLoading(), "Cancelled work changed current state.");
            });
            await OverviewSmokeCheckAsync(state, "old-generation-does-not-publish", async (refs, token) => {
                OverviewSmokeBuildCard(refs); await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, _navigationGeneration - 1);
                await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeLoading(), "Old generation changed the current status.");
            });
            await OverviewSmokeCheckAsync(state, "old-tree-success-does-not-mark-replacement-loaded", async (refs, token) => {
                var pending = new TaskCompletionSource<OverviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
                var work = OverviewSmokeComplete(refs, pending.Task, token); await FlushOverviewUiForSmokeAsync();
                var next = OverviewSmokeReset(); OverviewSmokeBuildCard(next); pending.SetResult(snapshot); await work; await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoading() && next.Os.Text == "", "Detached tree completion leaked into replacement status.");
            });
            await OverviewSmokeCheckAsync(state, "old-tree-failure-does-not-mark-replacement-failed", async (refs, token) => {
                var pending = new TaskCompletionSource<OverviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
                var work = OverviewSmokeComplete(refs, pending.Task, token); await FlushOverviewUiForSmokeAsync();
                var next = OverviewSmokeReset(); OverviewSmokeBuildCard(next); pending.SetException(new IOException("fixture stale failure")); await work; await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoading(), "Detached tree failure changed replacement state.");
            });
            await OverviewSmokeCheckAsync(state, "card-rebuild-retains-completed-state", async (refs, token) => {
                OverviewSmokeBuildCard(refs); await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token); await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeLoaded(), "Control did not load.");
                OverviewSmokeBuildCard(refs); OverviewSmokeRequire(OverviewSmokeLoaded(), "Recreated status label forgot a completed snapshot.");
            });
            await OverviewSmokeCheckAsync(state, "snapshot-failure-does-not-block-driver-completion", async (refs, token) => {
                await OverviewSmokeComplete(refs, Task.FromException<OverviewSnapshot>(new IOException("fixture hardware failure")), token);
                await FlushOverviewUiForSmokeAsync(); OverviewSmokeBuildCard(refs);
                OverviewSmokeRequire(OverviewSmokeFailed() && _overviewDriverStatusText?.Text == "●  Ovladač zjištěn", "Unrelated snapshot failure blocked cached driver status.");
            });
            await OverviewSmokeCheckAsync(state, "empty-cached-driver-is-not-reported-as-detected", async (refs, token) => {
                _gpuInfo = new GpuDriverInfo("Test", "Test", "", "", null);
                await CompleteOverviewDriverAsync(refs.Driver, token, _navigationGeneration); await FlushOverviewUiForSmokeAsync();
                OverviewSmokeBuildCard(refs); OverviewSmokeRequire(_overviewDriverStatusText?.Text == "●  Ovladač nezjištěn", "Empty driver version was reported as detected.");
            });
            await OverviewSmokeCheckAsync(state, "fresh-tree-does-not-inherit-previous-success", async (refs, token) => {
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token); await FlushOverviewUiForSmokeAsync();
                var next = OverviewSmokeReset(); OverviewSmokeBuildCard(next); OverviewSmokeRequire(OverviewSmokeLoading(), "Fresh data owner inherited a previous success.");
            });
    }
}
