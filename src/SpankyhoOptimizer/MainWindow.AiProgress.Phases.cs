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

    private sealed class AiProgressState
    {
        internal AiChoice[] Selected { get; init; } = Array.Empty<AiChoice>();
        internal bool Revert { get; init; }
        internal bool DryRun { get; init; }
        internal bool ExcludeOptions { get; init; }
        internal CancellationTokenSource Cts { get; init; } = null!;
        internal System.Diagnostics.Stopwatch TotalSw { get; set; } = null!;
        internal bool Cancelled { get; set; }
        internal Grid Overlay { get; set; } = null!;
        internal Border Card { get; set; } = null!;
        internal Grid Root { get; set; } = null!;
        internal TextBlock Summary { get; set; } = null!;
        internal TextBlock Current { get; set; } = null!;
        internal Grid Track { get; set; } = null!;
        internal Border Fill { get; set; } = null!;
        internal StackPanel RowsHost { get; set; } = null!;
        internal List<AiProgressRow> Rows { get; set; } = new();
        internal TextBlock ConsoleText { get; set; } = null!;
        internal ScrollViewer ConsoleScroll { get; set; } = null!;
        internal bool PopupClosed { get; set; }
        internal StackPanel Buttons { get; set; } = null!;
        internal Button CancelButton { get; set; } = null!;
        internal Button? TopClose { get; set; }
        internal Queue<string> Lines { get; set; } = new();
        internal System.Collections.Concurrent.ConcurrentQueue<(string Text, bool Error)> PendingLines { get; set; } = new();
        internal int[] AppendUiQueued { get; set; } = new int[1];
        internal long[] LastScriptOutputTicks { get; set; } = new long[1];
        internal int Completed { get; set; }
        internal int Failed { get; set; }
        internal bool FatalError { get; set; }
    }

    private void BuildAiProgressShell(AiProgressState state)
    {
        state.TotalSw = Stopwatch.StartNew();
        state.Cancelled = false;
        state.Overlay = CreateDialogOverlay(13000, 96);
        state.Card = CreateDialogCard(760, 680, z: 36);
        state.Root = CreateDialogLayout();
        var header = CreateDialogHeader(state.Revert ? "Obnova Windows AI" : "Windows AI — průběh");
        state.Summary = new TextBlock { Text = $"0 / {state.Selected.Length} modulů", FontSize = 12.5, Foreground = TextSecondaryBrush() };
        state.Current = new TextBlock { Text = "Připravuji…", FontSize = 13.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap };
        header.Children.Add(state.Summary); header.Children.Add(state.Current);

        state.Track = new Grid { Height = 6, Background = DialogInnerSurfaceBrush(), HorizontalAlignment = HorizontalAlignment.Stretch };
        state.Fill = new Border { Width = 0, Height = 6, CornerRadius = new CornerRadius(3), Background = ButtonVioletBrush(), HorizontalAlignment = HorizontalAlignment.Left };
        state.Track.Children.Add(state.Fill); header.Children.Add(state.Track); state.Root.Children.Add(header);
        var middle = new StackPanel { Spacing = 10 };

        state.RowsHost = new StackPanel { Spacing = 6 };
        state.Rows = new List<AiProgressRow>();
        foreach (var item in state.Selected)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.Children.Add(new TextBlock { Text = item.Label, FontSize = 12.5, Foreground = TextPrimaryBrush(), TextTrimming = TextTrimming.CharacterEllipsis });
            var st = new TextBlock { Text = "Čeká", FontSize = 11.5, Foreground = TextSecondaryBrush() };
            Grid.SetColumn(st, 1); row.Children.Add(st);
            var tm = new TextBlock { Text = "—", FontSize = 11.5, Foreground = TextSecondaryBrush(), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(tm, 2); row.Children.Add(tm);
            state.RowsHost.Children.Add(row);
            state.Rows.Add(new AiProgressRow { Choice = item, Status = st, Time = tm });
        }
        middle.Children.Add(new ScrollViewer { Content = state.RowsHost, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });

        state.ConsoleText = new TextBlock
        {
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.ConsoleScroll = new ScrollViewer
        {
            Content = state.ConsoleText,
            Height = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Background = DialogInnerSurfaceBrush(),
            Padding = new Thickness(12)
        };
        middle.Children.Add(state.ConsoleScroll);
        var middleScroll = DialogScroll(middle); Grid.SetRow(middleScroll, 1); state.Root.Children.Add(middleScroll);
    }

    private void AiClosePopup(AiProgressState state)
    {
            if (state.PopupClosed) return;
            state.PopupClosed = true;
            // Completed dialogs outlive the operation's disposed cancellation source.
            try { state.Cts.Cancel(); } catch (ObjectDisposedException) { }
            finally { UnmountDialog(state.Overlay); }
    }

    private void AiSchedulePendingDrain(AiProgressState state)
    {
            if (state.PopupClosed || Interlocked.Exchange(ref state.AppendUiQueued[0], 1) != 0) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (state.PopupClosed) return;
                    string? latest = null;
                    while (state.PendingLines.TryDequeue(out var pending))
                    {
                        string clean = pending.Text.Replace("\0", string.Empty).TrimEnd();
                        if (clean.Length == 0) continue;
                        state.Lines.Enqueue((pending.Error ? "ERR  " : string.Empty) + clean);
                        while (state.Lines.Count > 240) state.Lines.Dequeue();
                        latest = clean;
                    }
                    if (latest == null) return;
                    string consoleValue = string.Join(Environment.NewLine, state.Lines);
                    if (!string.Equals(state.ConsoleText.Text, consoleValue, StringComparison.Ordinal)) state.ConsoleText.Text = consoleValue;
                    if (!string.Equals(state.Current.Text, latest, StringComparison.Ordinal)) state.Current.Text = latest;
                    state.ConsoleScroll.ChangeView(null, state.ConsoleScroll.ScrollableHeight, null, true);
                }
                finally
                {
                    Interlocked.Exchange(ref state.AppendUiQueued[0], 0);
                    if (!state.PopupClosed && !state.PendingLines.IsEmpty) AiSchedulePendingDrain(state);
                }
            });
    }

    private void AiAppendLine(AiProgressState state, string line, bool error = false)
    {
            if (state.PopupClosed) return;
            Interlocked.Exchange(ref state.LastScriptOutputTicks[0], DateTime.UtcNow.Ticks);
            state.PendingLines.Enqueue((line, error));
            AiSchedulePendingDrain(state);
    }
}

