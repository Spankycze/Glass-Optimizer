using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadSpicetifyStatusAndHydrateAsyncPhase(StackPanel host, Button configButton, CancellationToken token, int generation)
    {
        try
        {
            var perf = System.Diagnostics.Stopwatch.StartNew();
            SpicetifyStatus status = await SpicetifyService.GetStatusAsync(token);
            long statusMs = perf.ElapsedMilliseconds;
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "spicetify") return;

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "spicetify" ||
                    host.Parent == null) return;
                var render = System.Diagnostics.Stopwatch.StartNew();
                host.Children.Clear();
                configButton.IsEnabled = status.SpicetifyInstalled;
                host.Children.Add(BuildSpicetifyStatusCard(status));
                host.Children.Add(BuildSpotifyInstallCard(status, token));
                _spicetifyCachedStatus = status;
                _spicetifyActionsBody = new StackPanel { Spacing = 10 };
                host.Children.Add(_spicetifyActionsBody);

                if (status.SpicetifyInstalled)
                {
                    _spicetifyTweaksBody = new StackPanel { Spacing = 12 };
                    _spicetifyExtensionsBody = new StackPanel { Spacing = 10 };
                    _spicetifyThemeBody = new StackPanel { Spacing = 10 };
                    host.Children.Add(BuildFlatSectionHeader(
                        "Spotify / Spicetify tweaky",
                        "Recommended + ruční nastavení přes Spicetify CLI"));
                    host.Children.Add(_spicetifyTweaksBody);
                    host.Children.Add(BuildDashboardExpander(
                        $"Extensions ({status.Extensions.Count})",
                        "Rozšíření Spicetify",
                        _spicetifyExtensionsBody));
                    host.Children.Add(BuildDashboardExpander(
                        "Themes",
                        "Theme a color scheme přes Spicetify CLI",
                        _spicetifyThemeBody));
                }

                CaptureSpicetifyPageCache();
                ScheduleDeferredSpicetifyActions(status, token);
                if (status.SpicetifyInstalled)
                {
                    ScheduleDeferredSpicetifySecondary(status, token);
                    ScheduleDeferredSpicetifyTheme(status, _spicetifyThemeBody!, token);
                }
                LogService.Info("performance", $"SPICETIFY_STATUS_DEFERRED statusMs={statusMs} renderMs={render.ElapsedMilliseconds} installed={status.SpicetifyInstalled}");
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("spicetify", "Deferred Spicetify status failed", ex);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "spicetify" ||
                    host.Parent == null) return;
                host.Children.Clear();
                host.Children.Add(new TextBlock
                {
                    Text = "Stav Spotify / Spicetify se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                host.Children.Add(QuickButton("Načíst znovu", () =>
                    LoadSpicetifyStatusAndHydrateAsync(host, configButton, token)));
            });
        }
    }
}
