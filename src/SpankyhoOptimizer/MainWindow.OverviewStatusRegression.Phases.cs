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

    private sealed class OverviewStatusSmokeState
    {
        internal List<object> Results { get; init; } = null!;
        internal int Failed { get; set; }
        internal OverviewSnapshot Snapshot { get; init; } = null!;
    }

    private OverviewTextRefs OverviewSmokeReset()
    {
            _section = "overview";
            _overviewSystemStatusText = null; _overviewDriverStatusText = null;
            _gpuInfo = new GpuDriverInfo("Test GPU", "Test", "1.0", "1.0", null);
            _gpuDetectionGeneration = GpuDriverService.DetectionCacheGeneration;
            return _overviewTextRefs = new OverviewTextRefs
            {
                Cpu = new(), Gpu = new(), Ram = new(), Disk = new(), Os = new(), Board = new(),
                Power = new(), Network = new(), Driver = new(), History = new(), Windows = new()
            };
    }

    private void OverviewSmokeBuildCard(OverviewTextRefs refs) => _ = BuildOverviewOptimizerStatusCard(new TextBlock { Text = "fixture" }, new TextBlock { Text = "fixture" });

    private Task OverviewSmokeComplete(OverviewTextRefs refs, Task<OverviewSnapshot> task, CancellationToken token,
        int? gen = null, Task<TweakBatchOverviewSnapshot>? historyTask = null) =>
            CompleteOverviewDashboardAsync(task, refs.Cpu, refs.Gpu, refs.Ram, refs.Disk, refs.Os, refs.Board,
                refs.Power, refs.Network, refs.Driver, refs.History, refs.Windows,
                token, gen ?? _navigationGeneration, historyTask);

    private async Task OverviewSmokeCheckAsync(OverviewStatusSmokeState state, string name, Func<OverviewTextRefs, CancellationToken, Task> action)
    {
            using var cts = new CancellationTokenSource();
            var refs = OverviewSmokeReset();
            try { await action(refs, cts.Token); state.Results.Add(new { name, outcome = "PASS" }); }
            catch (Exception ex) { state.Failed++; state.Results.Add(new { name, outcome = "FAIL", error = ex.Message }); }
            finally { cts.Cancel(); await FlushOverviewUiForSmokeAsync(); }
    }

    private static void OverviewSmokeRequire(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private bool OverviewSmokeLoaded() => _overviewSystemStatusText?.Text == "●  Systém načten";

    private bool OverviewSmokeLoading() => _overviewSystemStatusText?.Text == "●  Načítám systém…";

    private bool OverviewSmokeFailed() => _overviewSystemStatusText?.Text == "●  Systém se nepodařilo načíst";

    private async Task CheckOverviewStatusCasesAsync(OverviewStatusSmokeState state)
    {
        var snapshot = state.Snapshot;
            await OverviewSmokeCheckAsync(state, "snapshot-before-deferred-card", async (refs, token) => {
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token); await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(refs.Os.Text == snapshot.Windows, "Snapshot did not complete before fixture card.");
                OverviewSmokeBuildCard(refs); OverviewSmokeRequire(OverviewSmokeLoaded(), "Completed snapshot lost before status card construction.");
            });
            await OverviewSmokeCheckAsync(state, "driver-before-deferred-card", async (refs, token) => {
                await CompleteOverviewDriverAsync(refs.Driver, token, _navigationGeneration); await FlushOverviewUiForSmokeAsync();
                OverviewSmokeBuildCard(refs); OverviewSmokeRequire(_overviewDriverStatusText?.Text == "●  Ovladač zjištěn", "Cached driver completion lost before card construction.");
            });
            await OverviewSmokeCheckAsync(state, "worker-gpu-cache-completion-returns-to-ui", async (refs, token) => {
                // Force mocked persistent-cache I/O to complete on a worker.
                // Driver status and _gpuInfo must be committed on the WinUI dispatcher.
                _gpuInfo = null;
                var pending = new TaskCompletionSource<GpuDriverInfo?>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var completed = CompleteOverviewDriverAsync(refs.Driver, token,
                    _navigationGeneration, pending.Task);
                await Task.Run(() => pending.SetResult(
                    new GpuDriverInfo("Test GPU worker", "Test", "4.8", "4.8", null)), CancellationToken.None);
                await completed;
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeBuildCard(refs);
                OverviewSmokeRequire(_gpuInfo?.DisplayVersion == "4.8" &&
                    _overviewDriverStatusText?.Text == "●  Ovladač zjištěn" &&
                    refs.Driver.Text == "4.8",
                    "Worker cache completion mutated GPU state off UI or did not publish the driver.");
            });
            await OverviewSmokeCheckAsync(state, "snapshot-after-visible-card", async (refs, token) => {
                OverviewSmokeBuildCard(refs); OverviewSmokeRequire(OverviewSmokeLoading(), "Fresh card must begin in loading state.");
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token); await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeLoaded(), "Visible status did not complete.");
            });
            await OverviewSmokeCheckAsync(state, "worker-snapshot-completion-returns-to-ui", async (refs, token) => {
                OverviewSmokeBuildCard(refs);
                var pending = new TaskCompletionSource<OverviewSnapshot>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var completion = OverviewSmokeComplete(refs, pending.Task, token);
                // Force the hardware snapshot to finish on a ThreadPool worker.
                await Task.Run(() => pending.SetResult(snapshot), CancellationToken.None);
                await completion;
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoaded() && !string.IsNullOrWhiteSpace(refs.History.Text) &&
                    !refs.History.Text.Contains("Načítám", StringComparison.Ordinal),
                    "Async hardware completion failed to resume safe UI tweak status loading.");
            });
            await OverviewSmokeCheckAsync(state, "worker-direct-tweak-cache-read-blocked", async (refs, token) => {
                bool rejected = await Task.Run(() =>
                {
                    try { GetDetectedTweakStates(); return false; }
                    catch (InvalidOperationException) { return true; }
                }, CancellationToken.None);
                OverviewSmokeRequire(rejected, "Mutable cached tweak state was read outside WinUI dispatcher.");
            });
            await OverviewSmokeCheckAsync(state, "history-failure-after-hardware-does-not-spin", async (refs, token) => {
                OverviewSmokeBuildCard(refs);
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, historyTask:
                    Task.FromException<TweakBatchOverviewSnapshot>(new IOException("fixture: history unavailable")));
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoaded() && refs.Os.Text == snapshot.Windows &&
                    refs.History.Text == "Historie tweaků je dočasně nedostupná",
                    "History exception left permanent loading text or invalidated loaded hardware.");
            });
            await OverviewSmokeCheckAsync(state, "history-failure-before-card-still-visible", async (refs, token) => {
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, historyTask:
                    Task.FromException<TweakBatchOverviewSnapshot>(new IOException("fixture: history offline")));
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeBuildCard(refs);
                OverviewSmokeRequire(OverviewSmokeLoaded() && refs.History.Text == "Historie tweaků je dočasně nedostupná",
                    "Deferred History failure was lost before status card construction.");
            });
            await OverviewSmokeCheckAsync(state, "history-retry-restores-text", async (refs, token) => {
                OverviewSmokeBuildCard(refs);
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, historyTask:
                    Task.FromException<TweakBatchOverviewSnapshot>(new IOException("fixture: history offline")));
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(refs.History.Text == "Historie tweaků je dočasně nedostupná", "Failure fixture did not apply.");
                var recovered = new TweakBatchOverviewSnapshot(Array.Empty<TweakBatchRecord>(),
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase));
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, historyTask: Task.FromResult(recovered));
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoaded() && !string.IsNullOrWhiteSpace(refs.History.Text) &&
                    !refs.History.Text.Contains("Načítám", StringComparison.Ordinal) &&
                    refs.History.Text != "Historie tweaků je dočasně nedostupná",
                    "History retry did not replace the previous error state.");
            });
    }

    private async Task CheckOverviewStatusStaleCasesAsync(OverviewStatusSmokeState state)
    {
        var snapshot = state.Snapshot;
            await OverviewSmokeCheckAsync(state, "stale-history-failure-cannot-repaint-new-tree", async (refs, token) => {
                var pending = new TaskCompletionSource<TweakBatchOverviewSnapshot>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var completion = OverviewSmokeComplete(refs, Task.FromResult(snapshot), token, historyTask: pending.Task);
                await FlushOverviewUiForSmokeAsync();
                var replacement = OverviewSmokeReset();
                OverviewSmokeBuildCard(replacement);
                await Task.Run(() => pending.SetException(new IOException("fixture stale history failure")),
                    CancellationToken.None);
                await completion;
                await FlushOverviewUiForSmokeAsync();
                OverviewSmokeRequire(OverviewSmokeLoading() && string.IsNullOrEmpty(replacement.History.Text),
                    "Stale History failure repainted an unrelated Overview tree.");
            });
            await OverviewSmokeCheckAsync(state, "failure-before-deferred-card", async (refs, token) => {
                await OverviewSmokeComplete(refs, Task.FromException<OverviewSnapshot>(new IOException("fixture: snapshot unavailable")), token);
                await FlushOverviewUiForSmokeAsync(); OverviewSmokeBuildCard(refs); OverviewSmokeRequire(OverviewSmokeFailed(), "Snapshot failure remained a permanent loading state.");
            });
            await OverviewSmokeCheckAsync(state, "failure-after-visible-card", async (refs, token) => {
                OverviewSmokeBuildCard(refs); await OverviewSmokeComplete(refs, Task.FromException<OverviewSnapshot>(new IOException("fixture failure")), token);
                await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeFailed(), "Visible failure has no terminal state.");
            });
            await OverviewSmokeCheckAsync(state, "retry-replaces-error-with-loaded", async (refs, token) => {
                OverviewSmokeBuildCard(refs); await OverviewSmokeComplete(refs, Task.FromException<OverviewSnapshot>(new IOException("fixture failure")), token);
                await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeFailed(), "Failure state was not reached.");
                await OverviewSmokeComplete(refs, Task.FromResult(snapshot), token); await FlushOverviewUiForSmokeAsync(); OverviewSmokeRequire(OverviewSmokeLoaded(), "Retry did not recover status.");
            });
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

