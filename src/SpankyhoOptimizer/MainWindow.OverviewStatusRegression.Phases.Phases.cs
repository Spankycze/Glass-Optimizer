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

    private async Task CheckOverviewStatusCasesAsyncPhase(OverviewStatusSmokeState state, OverviewSnapshot snapshot)
    {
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
}
