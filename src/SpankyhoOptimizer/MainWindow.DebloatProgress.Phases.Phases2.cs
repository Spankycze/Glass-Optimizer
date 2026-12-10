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

    private async Task<DebloatRunOutcome> RunDebloatProgressBodyAsyncPhase(DebloatProgressState state)
    {
        try
        {
            var (loopHandled, loopResult) = await RunDebloatLoopPhaseAsync(state);
            if (loopHandled) return loopResult;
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
