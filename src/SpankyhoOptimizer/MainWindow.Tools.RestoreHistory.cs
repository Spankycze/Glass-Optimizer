using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    // The journal sits in ProgramData and carries every account of the machine.
    // Only a row this user wrote can be undone from this window; a row without an
    // account (written before the stamp existed) stays listed but offers nothing.
    private static bool OwnedOperation(OperationJournalEntry entry) =>
        entry.Sid is not null && entry.Sid == OperationJournalService.CurrentUserSid;

    // A removal that both succeeded and was read back is the only journal state
    // with a known undo target; an interrupted or unverified one leaves the
    // package state unknown.
    private static bool RestorableRemoval(OperationJournalEntry entry) =>
        entry.Area == "debloat" && entry.Action == "remove" && entry.State == "Verified" &&
        entry.Target.Length > 0 && OwnedOperation(entry);

    private const int RestoreHistoryWindowRows = 30;

    private const int RestoreHistoryPinnedRows = 12;

    // The list shows the newest operations, but an older restorable removal must
    // not lose its button just because it fell out of that window. The newest
    // row per such target is pinned in, bounded so a long journal cannot grow the
    // panel without limit. Rows arrive newest first from the reader.
    private static List<OperationJournalEntry> SelectRestoreRows(OperationJournalEntry[] journal)
    {
        var window = journal.Take(RestoreHistoryWindowRows).ToList();
        if (journal.Length <= window.Count) return window;

        var listedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in window)
        {
            if (entry.Area == "debloat" && entry.Action == "remove") listedTargets.Add(entry.Target);
        }

        var pinned = new List<OperationJournalEntry>();
        foreach (var entry in journal.Skip(RestoreHistoryWindowRows))
        {
            if (pinned.Count >= RestoreHistoryPinnedRows) break;
            if (!RestorableRemoval(entry) || !listedTargets.Add(entry.Target)) continue;
            pinned.Add(entry);
        }

        if (pinned.Count == 0) return window;
        return window.Concat(pinned).OrderByDescending(x => x.Time).ToList();
    }

    private async Task LoadRestoreHistoryAsync(StackPanel history, StackPanel batchHost, CancellationToken token)
    {
        int generation = _navigationGeneration;
        try
        {
            var (loadHandled, journal, batches) = await LoadRestoreHistoryLoadPhaseAsync(history, batchHost, token, generation);
            if (loadHandled) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                LoadRestoreHistoryRenderPhase(history, batchHost, token, generation, journal, batches);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("restore", "Restore history load failed", ex);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "restore" ||
                    !ReferenceEquals(_restoreHistoryHost, history) ||
                    !ReferenceEquals(_restoreBatchHost, batchHost)) return;
                history.Children.Clear();
                batchHost.Children.Clear();

                history.Children.Add(new TextBlock
                {
                    Text = "Historii změn se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                batchHost.Children.Add(new TextBlock
                {
                    Text = "Undo historii se nepodařilo načíst.",
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });

                var retry = QuickButton("Načíst znovu", () =>
                    LoadRestoreHistoryAsync(history, batchHost, token));
                history.Children.Add(retry);
            });
        }
    }

    private async Task RestoreTweakBatchAsync(TweakBatchRecord batch)
    {
        if (!await ShowStyledConfirmAsync("Vrátit dávku tweaků?", $"{batch.Items.Count} změn z {batch.Time:dd.MM.yyyy HH:mm}", "Vrátit", "Zrušit", batch.Area)) return;
        var errors = await TweakBatchHistoryService.RestoreAsync(batch.BatchId);
        InvalidateRestorePageCache();
        string detail = errors.Length == 0
            ? "Dávka byla vrácena a ověřena read-backem."
            : string.Join(Environment.NewLine, errors.Take(8));
        ShowActionFeedback(
            "Undo — " + batch.Area,
            errors.Length == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed,
            detail);
        await ShowMessageAsync("Undo", detail);
        await ShowSectionAsync("restore");
    }
}
