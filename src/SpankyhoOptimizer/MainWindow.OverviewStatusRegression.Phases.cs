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
            await CheckOverviewStatusCasesAsyncPhase(state, snapshot);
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
            await CheckOverviewStatusStaleCasesAsyncPhase(state, snapshot);
    }
}