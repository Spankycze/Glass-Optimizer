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

    private sealed class DebloatProgressState
    {
        internal InstalledAppInfo[] Apps { get; init; } = Array.Empty<InstalledAppInfo>();
        internal bool DryRun { get; init; }
        internal bool AllUsers { get; init; }
        internal CancellationTokenSource Cts { get; init; } = null!;
        internal Grid Overlay { get; set; } = null!;
        internal Border Card { get; set; } = null!;
        internal Grid Root { get; set; } = null!;
        internal TextBlock Summary { get; set; } = null!;
        internal TextBlock Current { get; set; } = null!;
        internal Grid Track { get; set; } = null!;
        internal Border Fill { get; set; } = null!;
        internal TextBlock Log { get; set; } = null!;
        internal ScrollViewer Scroll { get; set; } = null!;
        internal bool PopupClosed { get; set; }
        internal bool OperationFinished { get; set; }
        internal bool CancelRequested { get; set; }
        internal bool ReloadRequested { get; set; }
        internal Button? Cancel { get; set; }
        internal Button? Refresh { get; set; }
        internal Button? TopClose { get; set; }
        internal Queue<string> Lines { get; set; } = new();
        internal int[] ScrollUiQueued { get; set; } = new int[1];
        internal int Ok { get; set; }
        internal int Failed { get; set; }
        internal int Uncertain { get; set; }
        internal int AuditWarnings { get; set; }
        internal bool RemovalInFlight { get; set; }
        internal bool RemovalAttempted { get; set; }
        internal bool AllowAutomaticRefresh { get; set; }
    }

    private void BuildDebloaterProgressShell(DebloatProgressState state)
    {
        state.Overlay = CreateDialogOverlay(13000, 96);
        state.Card = CreateDialogCard(700, 680, z: 36);
        state.Root = CreateDialogLayout();
        var header = CreateDialogHeader("Debloater V3 — průběh");
        state.Summary = new TextBlock { Text = $"0 / {state.Apps.Length}", Foreground = TextSecondaryBrush() };
        state.Current = new TextBlock { Text = "Připravuji…", FontSize = 13.5, Foreground = ProgressBrush(), TextWrapping = TextWrapping.Wrap };
        header.Children.Add(state.Summary); header.Children.Add(state.Current);
        state.Track = new Grid { Height = 6, Background = DialogInnerSurfaceBrush(), HorizontalAlignment = HorizontalAlignment.Stretch };
        state.Fill = new Border { Width = 0, Height = 6, CornerRadius = new CornerRadius(3), Background = ProgressBrush(), HorizontalAlignment = HorizontalAlignment.Left };
        state.Track.Children.Add(state.Fill); header.Children.Add(state.Track); state.Root.Children.Add(header);
        state.Log = new TextBlock
        {
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.Scroll = new ScrollViewer
        {
            Content = state.Log,
            Height = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Background = DialogInnerSurfaceBrush(),
            Padding = new Thickness(12)
        };
        Grid.SetRow(state.Scroll, 1); state.Root.Children.Add(state.Scroll);
    }

    private void DebloatClosePopup(DebloatProgressState state)
    {
            if (state.PopupClosed) return;
            if (!state.OperationFinished)
            {
                // Cancellation is a request, not proof that an elevated Appx
                // removal has stopped. Keep the progress visible until the
                // in-flight step reports its outcome or cancellation.
                if (state.CancelRequested) return;
                state.CancelRequested = true;
                state.Current.Text = "Zastavuji další kroky; dokončuji probíhající operaci…";
                if (state.Cancel != null) { state.Cancel.IsEnabled = false; state.Cancel.Content = "Zastavuji…"; }
                try { state.Cts.Cancel(); } catch (ObjectDisposedException) { }
                return;
            }
            state.PopupClosed = true;
            UnmountDialog(state.Overlay);
    }

    private void DebloatProgressAdd(DebloatProgressState state, string text)
    {
            if (state.PopupClosed) return;
            state.Lines.Enqueue(text); while (state.Lines.Count > 200) state.Lines.Dequeue();
            string logValue = string.Join(Environment.NewLine, state.Lines);
            if (!string.Equals(state.Log.Text, logValue, StringComparison.Ordinal)) state.Log.Text = logValue;
            if (System.Threading.Interlocked.Exchange(ref state.ScrollUiQueued[0], 1) != 0) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (state.PopupClosed) return;
                    if (state.Scroll.XamlRoot != null)
                        state.Scroll.ChangeView(null, state.Scroll.ScrollableHeight, null, true);
                }
                finally { System.Threading.Interlocked.Exchange(ref state.ScrollUiQueued[0], 0); }
            });
    }

    private async Task<DebloatRunOutcome> RunDebloatProgressBodyAsync(DebloatProgressState state)
    {
        state.Ok = 0; state.Failed = 0; state.Uncertain = 0; state.AuditWarnings = 0;
        state.RemovalInFlight = false;
        state.RemovalAttempted = false;
        state.AllowAutomaticRefresh = false;
        try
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
                if (state.PopupClosed) return new DebloatRunOutcome(false, state.ReloadRequested);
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
            state.Current.Text = state.Uncertain > 0 ? $"Zastaveno • {state.Uncertain} neověřených, {state.Failed} chyb."
                : state.AuditWarnings > 0 ? $"Hotovo • {state.Ok} ověřeno, {state.Failed} chyb, {state.AuditWarnings} auditních upozornění."
                : state.Failed == 0 ? "Hotovo — všechny změny byly ověřené." : $"Hotovo s {state.Failed} chybami.";
            DebloatProgressAdd(state, state.Current.Text);
            if (!state.DryRun)
                ShowActionFeedback("Debloater", state.Failed == 0 && state.Uncertain == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed,
                    state.Failed == 0 && state.Uncertain == 0 && state.AuditWarnings == 0
                        ? $"{state.Ok}/{state.Apps.Length} balíků odebráno a ověřeno."
                        : state.Failed == 0 && state.Uncertain == 0
                            ? $"{state.Ok}/{state.Apps.Length} balíků odebráno a ověřeno, ale {state.AuditWarnings} auditních záznamů se nepodařilo dokončit."
                            : $"Ověřeno {state.Ok}/{state.Apps.Length}; chyby {state.Failed}; neověřeno {state.Uncertain}; auditní upozornění {state.AuditWarnings}. Neověřené balíčky před dalším pokusem zkontroluj v seznamu.");
            // Do not automatically navigate away from an state.Uncertain or
            // cancelled result; the user needs to see the warning first.
            state.AllowAutomaticRefresh = state.Uncertain == 0 && state.AuditWarnings == 0 &&
                !state.CancelRequested && !state.Cts.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            // A cancelled worker wait can end before the worker itself does.
            // Count the in-flight item as state.Uncertain, not as verified state.Failed.
            if (state.RemovalInFlight && !state.DryRun) state.Uncertain++;
            if (!state.PopupClosed)
            {
                state.Current.Text = $"Přerušeno • ověřeno {state.Ok}, chyby {state.Failed}, neověřeno {state.Uncertain}.";
                DebloatProgressAdd(state, "ZRUŠENO. U neověřeného balíčku obnov seznam aplikací a neopakuj odebrání naslepo.");
                if (!state.DryRun)
                    ShowActionFeedback("Debloater", ActionFeedbackKind.Failed,
                        $"Přerušeno: {state.Ok} ověřených, {state.Failed} chyb, {state.Uncertain} neověřených. Zbývající balíčky nebudou spuštěny.");
            }
        }
        catch (Exception ex)
        {
            LogService.Error("debloat", "Debloat progress state.Failed", ex);
            if (!state.PopupClosed)
            {
                state.Current.Text = "Operace selhala: " + ex.Message;
                DebloatProgressAdd(state, state.Current.Text);
                if (!state.DryRun) ShowActionFeedback("Debloater", ActionFeedbackKind.Failed, ex.Message);
            }
        }
        finally
        {
            // A successful removal also makes the cached Debloater page
            // stale. Invalidate after ANY real removal attempt, not only
            // cancellation/uncertainty; dry-run is strictly read-only.
            if (!state.DryRun && (state.RemovalAttempted || state.Cts.IsCancellationRequested || state.Uncertain > 0))
            {
                try { InstalledAppService.InvalidateCache(); }
                catch (Exception ex) { LogService.Error("debloat", "Inventory invalidation state.Failed", ex); }
                InvalidateDebloatPageCache();
            }
            state.OperationFinished = true;
            if (!state.PopupClosed)
            {
                state.Cancel!.Visibility = Visibility.Collapsed;
                // The warning tells the user to state.Refresh the list; give them
                // that action instead of leaving only the close button.
                if (!state.DryRun && (state.Uncertain > 0 || state.AuditWarnings > 0))
                    state.Refresh!.Visibility = Visibility.Visible;
                if (state.TopClose != null) state.TopClose.Visibility = Visibility.Visible;
                if (state.DryRun) { state.PopupClosed = true; UnmountDialog(state.Overlay); }
            }
        }
        return new DebloatRunOutcome(state.AllowAutomaticRefresh, state.ReloadRequested);
    }
}

