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
        return await RunDebloatProgressBodyAsyncPhase(state);
    }
}
