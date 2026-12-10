using System;
using System.Collections.Generic;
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

    private async Task<(bool Handled, DebloatRunOutcome Result)> RunDebloatLoopPhaseAsync(DebloatProgressState state)
    {
            for (int i = 0; i < state.Apps.Length; i++)
            {
                state.Cts.Token.ThrowIfCancellationRequested();
                var app = state.Apps[i];
                state.Current.Text = $"{i + 1}/{state.Apps.Length} • {app.DisplayName}";
                DebloatProgressAdd(state, $"[{i + 1}/{state.Apps.Length}] {app.DisplayName} …");
                if (!state.DryRun)
                {
                    state.RemovalAttempted = true;
                    state.RemovalInFlight = true;
                }
                var result = state.DryRun ? new DebloatResult(app, true, "Dry-run ověřen.", TimeSpan.FromMilliseconds(80)) : await DebloatService.RemoveAsync(app, state.Cts.Token, state.AllUsers);
                state.RemovalInFlight = false;
                // Record an already returned result even if cancellation was
                // requested while the worker was finishing. The next loop
                // iteration checks cancellation before starting any new app.
                if (state.PopupClosed) return (true, new DebloatRunOutcome(false, state.ReloadRequested));
                if (result.Success)
                {
                    state.Ok++;
                    if (result.AuditWarning) state.AuditWarnings++;
                    DebloatProgressAdd(state, $"  OK  {result.Message} ({result.Duration.TotalSeconds:0.0}s)");
                }
                else if (result.Unverified)
                {
                    state.Uncertain++;
                    DebloatProgressAdd(state, $"  NEOVĚŘENO  {result.Message}");
                }
                else { state.Failed++; DebloatProgressAdd(state, $"  CHYBA  {result.Message}"); }
                double ratio = (double)(i + 1) / Math.Max(1, state.Apps.Length);
                state.Fill.Width = Math.Max(0, (state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 650) * ratio);
                state.Summary.Text = $"{i + 1}/{state.Apps.Length} • OK {state.Ok} • Chyby {state.Failed} • Neověřeno {state.Uncertain} • Audit {state.AuditWarnings}";
                if (state.Uncertain > 0)
                {
                    // Do not start any further Appx removal while the prior
                    // worker-acknowledged result could not be verified.
                    DebloatProgressAdd(state, "ZASTAVENO: nejprve obnov seznam a ověř nejasný balíček.");
                    break;
                }
                if (state.AuditWarnings > 0)
                {
                    // The package was verified removed, but the journal is
                    // no longer reliable. Never start another destructive
                    // operation until the audit issue is investigated.
                    DebloatProgressAdd(state, "ZASTAVENO: ověřené odebrání, ale selhal auditní zápis. Další aplikace nebyly odebrány.");
                    break;
                }
            }
        return (false, default);
    }
}

