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

    private async Task<(bool Handled, OperationJournalEntry[] Journal, TweakBatchRecord[] Batches)> LoadRestoreHistoryLoadPhaseAsync(StackPanel history, StackPanel batchHost, CancellationToken token, int generation)
    {
            var journalTask = Task.Run(async () =>
                await OperationJournalReader.ReadRecentAsync(null, 200).ConfigureAwait(false), token);
            var batchesTask = Task.Run(async () =>
                await TweakBatchHistoryService.ReadRecentAsync(20).ConfigureAwait(false), token);
            await Task.WhenAll(journalTask, batchesTask).ConfigureAwait(false);
            var journal = await journalTask.ConfigureAwait(false);
            var batches = await batchesTask.ConfigureAwait(false);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "restore" ||
                !ReferenceEquals(_restoreHistoryHost, history) ||
                !ReferenceEquals(_restoreBatchHost, batchHost)) return (true, null!, null!);
        return (false, journal, batches);
    }

    private void LoadRestoreHistoryRenderPhase(StackPanel history, StackPanel batchHost, CancellationToken token, int generation, OperationJournalEntry[] journal, TweakBatchRecord[] batches)
    {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "restore" ||
                !ReferenceEquals(_restoreHistoryHost, history) ||
                !ReferenceEquals(_restoreBatchHost, batchHost)) return;
            history.Children.Clear();
            var undoOffered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in SelectRestoreRows(journal))
            {
                bool undoable = RestorableRemoval(e) && undoOffered.Add(e.Target);
                if (!undoable)
                {
                    history.Children.Add(new TextBlock { Text = $"{e.Time:dd.MM HH:mm} • {e.Area} • {e.Target} • {e.State}", FontSize = 11.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                    continue;
                }
                string fullName = e.Target;
                string? displayName = DebloatJournalDisplayName(journal, e.Id);
                var undoRow = new Grid { ColumnSpacing = 10 };
                undoRow.ColumnDefinitions.Add(new ColumnDefinition());
                undoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                undoRow.Children.Add(new TextBlock { Text = $"{e.Time:dd.MM HH:mm} • {e.Area} • {e.Target} • {e.State}", FontSize = 11.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                var undoButton = QuickButton("Obnovit aplikaci", () => RestoreDebloatAsync(fullName, displayName));
                Grid.SetColumn(undoButton, 1);
                undoRow.Children.Add(undoButton);
                history.Children.Add(undoRow);
            }
            if (journal.Length == 0) history.Children.Add(new TextBlock { Text = "Zatím nejsou zaznamenané žádné změny.", Foreground = TextSecondaryBrush() });

            batchHost.Children.Clear();
            foreach (var batch in batches)
            {
                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var txt = new StackPanel { Spacing = 2 };
                txt.Children.Add(new TextBlock { Text = $"{batch.Time:dd.MM.yyyy HH:mm} • {batch.Area} • {batch.Items.Count} změn", FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush() });
                txt.Children.Add(new TextBlock { Text = batch.Restored ? "Vráceno" : string.Join(" • ", batch.Items.Take(4).Select(x => x.Name)), FontSize = 11, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                row.Children.Add(txt);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                buttons.Children.Add(QuickButton("Položky", async () => await ShowBatchItemsAsync(batch)));
                var undo = QuickButton(batch.Restored ? "Vráceno" : "Vrátit dávku", async () => await RestoreTweakBatchAsync(batch)); undo.IsEnabled = !batch.Restored;
                buttons.Children.Add(undo);
                Grid.SetColumn(buttons, 1); row.Children.Add(buttons);
                batchHost.Children.Add(new Border { Background = SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = new Thickness(_darkTheme ? 1.15 : 1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = row });
            }
            if (batches.Length == 0) batchHost.Children.Add(new TextBlock { Text = "Zatím nejsou žádné vratné dávky tweaků.", Foreground = TextSecondaryBrush() });
    }
}

