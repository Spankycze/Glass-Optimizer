using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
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

    private async Task RunDnsBenchmarkRunAsync(DnsBenchmarkPopupState state)
    {
        var completed = new List<DnsBenchmarkResult>();
        var benchmarkClock = Stopwatch.StartNew();
        var progress = new Progress<DnsBenchmarkProgress>(p =>
        {
            if (state.PopupClosed) return;
            if (p.Result != null) completed.Add(p.Result);
            double width = state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 610;
            int progressDone = p.TotalQueries > 0 ? p.CompletedQueries : p.Completed;
            int progressTotal = p.TotalQueries > 0 ? p.TotalQueries : p.Total;
            state.Fill.Width = width * progressDone / Math.Max(1d, progressTotal);
            int percent = (int)Math.Round(progressDone * 100d / Math.Max(1, progressTotal));
            state.Status.Text = $"Testuji DNS resolvery… {percent} % • {PhaseLabel(p.Phase)}";

            string eta = "počítám ETA…";
            if (progressDone > 0 && progressDone < progressTotal)
            {
                double remainingSeconds = benchmarkClock.Elapsed.TotalSeconds * (progressTotal - progressDone) / progressDone;
                eta = "ETA ~" + TimeSpan.FromSeconds(remainingSeconds).ToString(@"mm\:ss");
            }
            state.Detail.Text = $"{p.Completed}/{p.Total} resolverů • {p.CompletedQueries}/{p.TotalQueries} dotazů • {benchmarkClock.Elapsed.ToString(@"mm\:ss")} • {eta} • {p.CurrentName}";

            var alive = completed
                .Where(x => x.IsAlive && !x.RedirectsNxDomain)
                .OrderByDescending(x => x.OverallScore)
                .Take(10)
                .ToArray();

            state.SummaryText.Text = alive.Length == 0
                ? $"Hotovo {p.Completed}/{p.Total} • zatím bez validní odpovědi"
                : $"Hotovo {p.Completed}/{p.Total} • odpovědělo {completed.Count(x => x.IsAlive)} • Best overall {alive[0].Name} • score {alive[0].OverallScore:0.0}";

            state.ResultsHost.Children.Clear();
            foreach (var item in alive)
            {
                state.ResultsHost.Children.Add(InsightRow(
                    $"{item.Name}  [{item.Protocol}]  {item.Address}",
                    $"Score {item.OverallScore:0.0} • avg {item.AverageMs:0.0} ms • jitter {item.JitterMs:0.0} • {item.HealthStatus}"));
            }
        });
        try
        {
            var measured = await DnsBenchmarkService.RunAsync(progress, state.PopupToken);
            if (state.PopupClosed || state.PopupToken.IsCancellationRequested) return;
            var alive = measured.Where(x => x.IsAlive).ToArray();
            state.Fill.Width = state.Track.ActualWidth > 0 ? state.Track.ActualWidth : 610;
            state.Status.Text = "Test DNS dokončen.";
            state.Detail.Text = $"{measured.Count} resolverů • odpovědělo {alive.Length}";

            benchmarkClock.Stop();
            state.FinalResults = measured
                .OrderBy(x => x.IsAlive ? 0 : 1)
                .ThenBy(x => x.RedirectsNxDomain ? 1 : 0)
                .ThenByDescending(x => x.OverallScore)
                .ToArray();
            _lastDnsDashboardResults = state.FinalResults;
            if (_section == "network" && _networkDnsChartHost != null)
                RenderDnsDashboardChart(_networkDnsChartHost, _lastDnsDashboardResults);
            state.Filter.Visibility = Visibility.Visible;
            state.ResultsTitle.Text = "Výsledky";
            RenderDnsFinalResults(state);

            state.ApplicableResults = measured
                .Where(x => x.IsAlive &&
                            string.IsNullOrWhiteSpace(x.Error) &&
                            !x.RedirectsNxDomain &&
                            x.Protocol == DnsResolverProtocol.UdpTcp &&
                            IPAddress.TryParse(x.Address, out _))
                .OrderBy(x => x.AverageMs)
                .ToArray();

            state.ResolverPicker.Items.Clear();
            foreach (var item in state.ApplicableResults
                .OrderByDescending(x => x.OverallScore)
                .Take(50))
            {
                state.ResolverPicker.Items.Add(new ComboBoxItem
                {
                    Content = $"{item.Name} • {item.Address} • score {item.OverallScore:0.0} • {item.AverageMs:0.0} ms",
                    Tag = item
                });
            }
            if (state.ResolverPicker.Items.Count > 0) state.ResolverPicker.SelectedIndex = 0;

            if (state.ApplicableResults.Length > 0)
            {
                state.ApplyPanel.Visibility = Visibility.Visible;
                state.ApplyActions.Visibility = Visibility.Visible;
                state.ApplyBestButton.IsEnabled = true;
                state.ApplyFastestButton.IsEnabled = true;
                state.ApplySelectedButton.IsEnabled = state.ResolverPicker.SelectedItem != null;
            }

            var valid = measured.Where(x => x.IsAlive && string.IsNullOrWhiteSpace(x.Error) && !x.RedirectsNxDomain).ToArray();
            var bestOverall = valid.OrderByDescending(x => x.OverallScore).FirstOrDefault();
            var fastest = valid.OrderBy(x => x.AverageMs).FirstOrDefault();
            var stable = valid.OrderBy(x => x.JitterMs).FirstOrDefault();

            state.SummaryText.Text = valid.Length == 0
                ? "Žádný validní resolver neodpověděl."
                : $"Nejlepší celkově: {bestOverall?.Name} • skóre {bestOverall?.OverallScore:0.0} | Nejrychlejší: {fastest?.Name} • {fastest?.AverageMs:0.0} ms | Nejstabilnější: {stable?.Name} • jitter {stable?.JitterMs:0.0} ms";
            state.Detail.Text = $"{measured.Count} resolverů • odpovědělo {alive.Length} • čas {benchmarkClock.Elapsed.ToString(@"mm\:ss")}";
        }
        catch (OperationCanceledException)
        {
            if (!state.PopupClosed)
            {
                state.Status.Text = "Test DNS zrušen.";
                state.SummaryText.Text = completed.Count == 0
                    ? "Nebyl dokončen žádný resolver."
                    : $"Zpracováno {completed.Count} resolverů před zrušením.";
            }
        }
        catch (Exception ex)
        {
            LogService.Error("network", "DNS benchmark popup failed", ex);
            if (!state.PopupClosed)
            {
                state.Status.Text = "Test DNS selhal.";
                state.SummaryText.Text = ex.Message;
            }
        }
        finally
        {
            state.BenchmarkFinished = true;
            if (!state.PopupClosed)
            {
                state.CancelButton.Content = "Zavřít";
                state.CancelButton.Visibility = Visibility.Visible;
                if (state.TopClose != null) state.TopClose.Visibility = Visibility.Visible;
            }
            else
            {
                state.PopupCts.Dispose();
            }
        }
    }
}

