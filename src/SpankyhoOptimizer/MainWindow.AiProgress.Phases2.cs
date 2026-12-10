using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunAiProgressBodyAsync(AiProgressState state)
    {
        state.Completed = 0;
        state.Failed = 0;
        state.FatalError = false;
        try
        {
            AiAppendLine(state, "Připravuji RemoveWindowsAI…");
            foreach (var row in state.Rows)
            {
                state.Cts.Token.ThrowIfCancellationRequested();
                row.Status.Text = "Běží";
                row.Status.Foreground = TextSecondaryBrush();
                state.Current.Text = $"{row.Choice.Label} — spouštím…";
                AiAppendLine(state, $"=== {row.Choice.Label} ({row.Choice.Key}) ===");
                var sw = Stopwatch.StartNew();
                string opId = ErrorService.NewCorrelationId();
                await OperationJournalService.WriteAsync(opId, "ai", state.Revert ? "revert" : "apply", row.Choice.Key, "Started", row.Choice.Label, state.Cts.Token);
                using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(state.Cts.Token);
                Task heartbeatTask = RunAiHeartbeatAsync(row.Choice, sw, state.Current,
                    () => TimeSpan.FromTicks(Math.Max(0, DateTime.UtcNow.Ticks - Interlocked.Read(ref state.LastScriptOutputTicks[0]))),
                    heartbeatCts.Token);
                try
                {
                    var request = BuildAiWorkerRequest(row.Choice, state.Revert, state.ExcludeOptions);
                    var result = state.DryRun
                        ? await SimulateAiStepAsync(row.Choice, state.Cts.Token, line => AiAppendLine(state, line))
                        : await ZoicwareToolsService.RunAiOperationStreamingAsync(request,
                            state.Cts.Token, line => AiAppendLine(state, line), line => AiAppendLine(state, line, true));
                    sw.Stop();
                    if (!result.Success) throw new InvalidOperationException($"Proces skončil kódem {result.ExitCode}.");
                    state.Completed++;
                    row.Status.Text = "Dokončeno";
                    row.Status.Foreground = UiBrush("SpankySuccessBrush");
                    row.Time.Text = $"{sw.Elapsed.TotalSeconds:0.0}s";
                    AiAppendLine(state, $"HOTOVO: {row.Choice.Label} ({sw.Elapsed.TotalSeconds:0.0}s)");
                    await OperationJournalService.WriteAsync(opId, "ai", state.Revert ? "revert" : "apply", row.Choice.Key, "ProcessCompleted", $"Exit code 0 • {sw.Elapsed.TotalSeconds:0.0}s", CancellationToken.None);
                }
                catch (OperationCanceledException) { throw; }
                catch (TimeoutException ex)
                {
                    sw.Stop(); state.Failed++;
                    row.Status.Text = "Timeout";
                    row.Status.Foreground = UiBrush("SpankyWarningBrush");
                    row.Time.Text = $"{sw.Elapsed.TotalSeconds:0.0}s";
                    AiAppendLine(state, $"TIMEOUT: {row.Choice.Label}: {ex.Message}", true);
                    AiAppendLine(state, "Procesní strom byl ukončen. Můžeš pokračovat dalšími moduly nebo operaci zavřít.", true);
                    LogService.Error("ai", $"Module {row.Choice.Key} timed out", ex);
                    try { await OperationJournalService.WriteAsync(opId, "ai", state.Revert ? "revert" : "apply", row.Choice.Key, "TimedOut", ex.Message, CancellationToken.None); } catch { }
                }
                catch (Exception ex)
                {
                    sw.Stop(); state.Failed++;
                    row.Status.Text = "Chyba";
                    row.Status.Foreground = UiBrush("SpankyWarningBrush");
                    row.Time.Text = $"{sw.Elapsed.TotalSeconds:0.0}s";
                    AiAppendLine(state, $"CHYBA: {row.Choice.Label}: {ex.Message}", true);
                    LogService.Error("ai", $"Module {row.Choice.Key} state.Failed", ex);
                    try { await OperationJournalService.WriteAsync(opId, "ai", state.Revert ? "revert" : "apply", row.Choice.Key, "Failed", ex.Message, CancellationToken.None); } catch { }
                }
                finally
                {
                    await heartbeatCts.CancelAsync();
                    try { await heartbeatTask; } catch (OperationCanceledException) { }
                }
                double ratio = state.Selected.Length == 0 ? 1 : (double)(state.Completed + state.Failed) / state.Selected.Length;
                state.Fill.Width = Math.Max(0, (state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 700) * ratio);
                state.Summary.Text = $"{state.Completed + state.Failed} / {state.Selected.Length} modulů • OK {state.Completed} • Chyby {state.Failed}";
            }

            state.Current.Text = state.Failed == 0 ? "Všechny vybrané AI moduly byly zpracované." : $"Dokončeno s {state.Failed} chybami.";
            AiAppendLine(state, state.Current.Text, state.Failed > 0);
        }
        catch (OperationCanceledException)
        {
            state.Cancelled = true;
            state.Current.Text = "Operace byla zrušena.";
            AiAppendLine(state, "Operace byla zrušena uživatelem.", true);
        }
        catch (Exception ex)
        {
            state.FatalError = true;
            LogService.Error("ai", "AI progress state.Failed", ex);
            if (!state.PopupClosed)
            {
                state.Current.Text = "Operace selhala: " + ex.Message;
                AiAppendLine(state, state.Current.Text, true);
                ShowActionFeedback("Windows AI", ActionFeedbackKind.Failed, ex.Message);
            }
        }
        finally
        {
            state.TotalSw.Stop();
            int processed = state.Completed + state.Failed;
            int pending = Math.Max(0, state.Selected.Length - processed);
            _lastAiProgressFinalSummary =
                $"AI FINAL | OK {state.Completed} | Chyby {state.Failed} | Zrušeno {(state.Cancelled ? 1 : 0)} | Nezpracováno {pending} | Fatální {(state.FatalError ? 1 : 0)} | {state.TotalSw.Elapsed.TotalSeconds:0.0}s";
            AiAppendLine(state, _lastAiProgressFinalSummary, state.Failed > 0 || state.Cancelled);
            LogService.Info("ai", _lastAiProgressFinalSummary);

            if (!state.PopupClosed)
            {
                state.CancelButton.Visibility = Visibility.Collapsed;
                if (state.TopClose != null) state.TopClose.Visibility = Visibility.Visible;
            }
            if (state.Selected.Length > 0)
            {
                double ratio = (double)(state.Completed + state.Failed) / state.Selected.Length;
                state.Fill.Width = Math.Max(0, (state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 700) * ratio);
            }
            if (!state.PopupClosed && state.DryRun)
            {
                UnmountDialog(state.Overlay);
            }
            else if (!state.PopupClosed && !state.Cancelled && !state.FatalError && state.Failed == 0)
            {
                try
                {
                    await Task.Delay(800, state.Cts.Token);
                }
                catch (OperationCanceledException) when (state.Cts.IsCancellationRequested)
                {
                    // User closed the popup during the success linger.
                }
                if (!state.PopupClosed)
                    UnmountDialog(state.Overlay);
            }
        }
    }
}

