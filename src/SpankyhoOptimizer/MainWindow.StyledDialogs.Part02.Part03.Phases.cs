using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class PowerProfilePopupState
    {
        internal TaskCompletionSource<bool> Tcs { get; init; }
        internal CancellationTokenSource Cts { get; init; }
        internal Grid Overlay { get; set; } = null!;
        internal Border Card { get; set; } = null!;
        internal Grid Root { get; set; } = null!;
        internal TextBlock Summary { get; set; } = null!;
        internal TextBlock Current { get; set; } = null!;
        internal TextBlock Detail { get; set; } = null!;
        internal Grid Track { get; set; } = null!;
        internal Border Fill { get; set; } = null!;
        internal TextBlock LogText { get; set; } = null!;
        internal ScrollViewer LogScroll { get; set; } = null!;
        internal bool Finished { get; set; }
        internal DialogCloseGate CloseGate { get; set; } = null!;
        internal Button? TopClose { get; set; }
        internal Queue<string> Lines { get; set; } = new();
        internal string? LastProgressLogEntry { get; set; }
        internal int ExitCode { get; set; }
    }

    private void BuildPowerProfileShell(PowerProfilePopupState state)
    {
        state.Overlay = CreateDialogOverlay(12000, 96);

        state.Card = CreateDialogCard(700, 680, z: 36);

        state.Root = CreateDialogLayout();

        var header = CreateDialogHeader("Power Plan — Recommended");

        state.Summary = new TextBlock { Text = "0 / 34 změn", FontSize = 13.3, Foreground = DialogSecondaryTextBrush() };

        state.Current = new TextBlock { Text = "Připravuji…", FontSize = 13.5, Foreground = ProgressBrush(), TextWrapping = TextWrapping.Wrap };

        state.Detail = new TextBlock { Text = "Čekám na dokončení operace…", FontSize = 12, Foreground = DialogSecondaryTextBrush(), TextWrapping = TextWrapping.Wrap };

        header.Children.Add(state.Summary); header.Children.Add(state.Current); header.Children.Add(state.Detail);

        state.Track = new Grid { Height = 7, Background = _darkTheme ? GlassTrackBrush() : SurfaceAltBrush(), HorizontalAlignment = HorizontalAlignment.Stretch };

        state.Fill = new Border { Width = 0, Height = 7, CornerRadius = new CornerRadius(3.5), Background = ProgressBrush(), HorizontalAlignment = HorizontalAlignment.Left };

        state.Track.Children.Add(state.Fill); header.Children.Add(state.Track); state.Root.Children.Add(header);

        var middle = new StackPanel { Spacing = 10 };

        middle.Children.Add(new TextBlock { Text = "Průběh změn", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = DialogSecondaryTextBrush() });

        state.LogText = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11.5, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };

        state.LogScroll = new ScrollViewer { Content = state.LogText, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Background = _darkTheme ? DialogInnerSurfaceBrush() : SurfaceAltBrush(), Padding = new Thickness(12) };

        middle.Children.Add(state.LogScroll);

        var middleScroll = DialogScroll(middle); Grid.SetRow(middleScroll, 1); state.Root.Children.Add(middleScroll);
    }

    private Progress<PerformanceProfilesService.PowerProfileProgress> CreatePowerProfileProgress(PowerProfilePopupState state)
    {
        return new Progress<PerformanceProfilesService.PowerProfileProgress>(p =>
        {

            if (state.CloseGate.Closed) return;

            double width = state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 520;

            double targetWidth = width * Math.Clamp(p.Percent, 0, 100) / 100d;

            if (Math.Abs(state.Fill.Width - targetWidth) >= 0.5) state.Fill.Width = targetWidth;

            string summaryValue = $"{Math.Min(p.Current, 34)} / 34 změn • {p.Percent} %";

            if (!string.Equals(state.Summary.Text, summaryValue, StringComparison.Ordinal)) state.Summary.Text = summaryValue;

            if (!string.Equals(state.Current.Text, p.Stage, StringComparison.Ordinal)) state.Current.Text = p.Stage;

            if (!string.Equals(state.Detail.Text, p.Detail, StringComparison.Ordinal)) state.Detail.Text = p.Detail;

            if (p.Stage is "Aplikuji" or "Ověření")

            {

                string logEntry = (p.Stage == "Ověření" ? "✓ " : "• ") + p.Detail;

                if (!string.Equals(state.LastProgressLogEntry, logEntry, StringComparison.Ordinal))

                {

                    state.LastProgressLogEntry = logEntry;

                    state.Lines.Enqueue(logEntry);

                    while (state.Lines.Count > 100) state.Lines.Dequeue();

                    string logValue = string.Join(Environment.NewLine, state.Lines);

                    if (!string.Equals(state.LogText.Text, logValue, StringComparison.Ordinal)) state.LogText.Text = logValue;

                    DispatcherQueue.TryEnqueue(() =>

                    {

                        if (state.CloseGate.Closed) return;

                        try { if (state.LogScroll.XamlRoot != null) state.LogScroll.ChangeView(null, state.LogScroll.ScrollableHeight, null, true); } catch { }

                    });

                }

            }
        }
        );
    }

}
