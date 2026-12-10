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
    private async Task<int> RunPowerProfileProgressPopupAsync(bool autoClose = false)

    {

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var cts = new CancellationTokenSource();

        var overlay = CreateDialogOverlay(12000, 96);

        var card = CreateDialogCard(700, 680, z: 36);

        var root = CreateDialogLayout();

        var header = CreateDialogHeader("Power Plan — Recommended");

        var summary = new TextBlock { Text = "0 / 34 změn", FontSize = 13.3, Foreground = DialogSecondaryTextBrush() };

        var current = new TextBlock { Text = "Připravuji…", FontSize = 13.5, Foreground = ProgressBrush(), TextWrapping = TextWrapping.Wrap };

        var detail = new TextBlock { Text = "Čekám na dokončení operace…", FontSize = 12, Foreground = DialogSecondaryTextBrush(), TextWrapping = TextWrapping.Wrap };

        header.Children.Add(summary); header.Children.Add(current); header.Children.Add(detail);

        var track = new Grid { Height = 7, Background = _darkTheme ? GlassTrackBrush() : SurfaceAltBrush(), HorizontalAlignment = HorizontalAlignment.Stretch };

        var fill = new Border { Width = 0, Height = 7, CornerRadius = new CornerRadius(3.5), Background = ProgressBrush(), HorizontalAlignment = HorizontalAlignment.Left };

        track.Children.Add(fill); header.Children.Add(track); root.Children.Add(header);

        var middle = new StackPanel { Spacing = 10 };

        middle.Children.Add(new TextBlock { Text = "Průběh změn", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = DialogSecondaryTextBrush() });

        var logText = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11.5, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap };

        var logScroll = new ScrollViewer { Content = logText, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Background = _darkTheme ? DialogInnerSurfaceBrush() : SurfaceAltBrush(), Padding = new Thickness(12) };

        middle.Children.Add(logScroll);

        var middleScroll = DialogScroll(middle); Grid.SetRow(middleScroll, 1); root.Children.Add(middleScroll);

        bool finished = false;

        var closeGate = new DialogCloseGate(overlay, cts, tcs, UnmountDialog, () => finished);



        card.Child = root;

        var topClose = MountDialog(overlay, card, closeGate.Close);

        var lines = new Queue<string>(128);

        string? lastProgressLogEntry = null;

        int exitCode = -1;

        var progress = new Progress<PerformanceProfilesService.PowerProfileProgress>(p =>

        {

            if (closeGate.Closed) return;

            double width = track.ActualWidth > 0 ? track.ActualWidth : 520;

            double targetWidth = width * Math.Clamp(p.Percent, 0, 100) / 100d;

            if (Math.Abs(fill.Width - targetWidth) >= 0.5) fill.Width = targetWidth;

            string summaryValue = $"{Math.Min(p.Current, 34)} / 34 změn • {p.Percent} %";

            if (!string.Equals(summary.Text, summaryValue, StringComparison.Ordinal)) summary.Text = summaryValue;

            if (!string.Equals(current.Text, p.Stage, StringComparison.Ordinal)) current.Text = p.Stage;

            if (!string.Equals(detail.Text, p.Detail, StringComparison.Ordinal)) detail.Text = p.Detail;

            if (p.Stage is "Aplikuji" or "Ověření")

            {

                string logEntry = (p.Stage == "Ověření" ? "✓ " : "• ") + p.Detail;

                if (!string.Equals(lastProgressLogEntry, logEntry, StringComparison.Ordinal))

                {

                    lastProgressLogEntry = logEntry;

                    lines.Enqueue(logEntry);

                    while (lines.Count > 100) lines.Dequeue();

                    string logValue = string.Join(Environment.NewLine, lines);

                    if (!string.Equals(logText.Text, logValue, StringComparison.Ordinal)) logText.Text = logValue;

                    DispatcherQueue.TryEnqueue(() =>

                    {

                        if (closeGate.Closed) return;

                        try { if (logScroll.XamlRoot != null) logScroll.ChangeView(null, logScroll.ScrollableHeight, null, true); } catch { }

                    });

                }

            }

        });

        try

        {

            LogService.Info("POWER_PROGRESS_POPUP_START");

            string result = await PerformanceProfilesService.ApplyPerformancePowerProfileAsync(progress, cts.Token);

            if (closeGate.Closed || cts.IsCancellationRequested)

            {

                exitCode = -2;

                return exitCode;

            }

            PowerPlanStateService.InvalidateCache();

            var snap = await PowerPlanStateService.ReadAsync(forceRefresh: true);

            if (closeGate.Closed || cts.IsCancellationRequested)

            {

                exitCode = -2;

                return exitCode;

            }

            var critical = EvaluateCriticalPowerState(snap);

            int total = critical.Total;

            int active = Math.Max(0, total - critical.Drift);

            exitCode = critical.ActiveOk && critical.Drift == 0 && total > 0 ? 0 : 2;

            double finalWidth = track.ActualWidth > 0 ? track.ActualWidth : 520;

            if (Math.Abs(fill.Width - finalWidth) >= 0.5) fill.Width = finalWidth;

            string finalSummary = $"{active} / {total} critical ověřeno • 100 %";

            string finalCurrent = exitCode == 0 ? "Hotovo — Recommended profil je aktivní" : "Finální ověření není kompletní";

            string finalDetail = $"Finální ověření: {active}/{total} • aktivní plán {(critical.ActiveOk ? "OK" : "NE")} • {PerformanceProfilesService.GetCpuName()}";

            if (!string.Equals(summary.Text, finalSummary, StringComparison.Ordinal)) summary.Text = finalSummary;

            if (!string.Equals(current.Text, finalCurrent, StringComparison.Ordinal)) current.Text = finalCurrent;

            if (!string.Equals(detail.Text, finalDetail, StringComparison.Ordinal)) detail.Text = finalDetail;

            lines.Enqueue((exitCode == 0 ? "✓ " : "! ") + $"Ověření: {active}/{total} • aktivní plán {(critical.ActiveOk ? "OK" : "NE")}");

            logText.Text = string.Join(Environment.NewLine, lines);

            SystemInfoService.InvalidateDynamic();

            LogService.Info($"POWER_PROGRESS_POPUP_OK activeGuid={critical.ActiveOk} critical={active}/{total} | " + result.Replace(Environment.NewLine, " | "));

        }

        catch (OperationCanceledException) when (cts.IsCancellationRequested)

        {

            exitCode = -2;

            LogService.Info("power", "Power Recommended popup cancelled by user.");

        }

        catch (Exception ex)

        {

            exitCode = -1;

            if (!closeGate.Closed)

            {

                current.Text = "Chyba při aplikaci Recommended profilu";

                detail.Text = ex.Message;

                lines.Enqueue("✕ " + ex.Message);

                logText.Text = string.Join(Environment.NewLine, lines);

            }

            LogService.Error("Power progress popup failed", ex);

        }

        finished = true;



        // A fully verified Recommended profile is a completed transient operation.

        // Keep the success state visible briefly, then close automatically.

        // Failures stay open so the user can inspect the read-back/log.

        if (autoClose || exitCode == 0)

        {

            if (!autoClose) await Task.Delay(700);

            overlay.Visibility = Visibility.Collapsed;

            await Task.Delay(100);

            try { UnmountDialog(overlay); } catch { }

            return exitCode;

        }



        await tcs.Task;

        return exitCode;

    }
}
