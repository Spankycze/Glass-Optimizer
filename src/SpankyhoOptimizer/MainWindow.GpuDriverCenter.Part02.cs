using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void ScheduleGpuDriverCards(CancellationToken token)
    {
        if (_gpuDriverCardsHost == null || ReferenceEquals(_gpuDriverCardsQueuedHost, _gpuDriverCardsHost) || _gpuDriverCardsHost.Children.Count >= 2) return;
        int generation = _navigationGeneration;
        var cardsHost = _gpuDriverCardsHost;
        _gpuDriverCardsQueuedHost = cardsHost;
        long totalUiMs = 0;

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu" || !ReferenceEquals(_gpuDriverCardsHost, cardsHost) || cardsHost == null || cardsHost.Parent == null || cardsHost.Children.Count >= 2)
            {
                if (ReferenceEquals(_gpuDriverCardsQueuedHost, cardsHost)) _gpuDriverCardsQueuedHost = null;
                return;
            }

            var officialSw = System.Diagnostics.Stopwatch.StartNew();
            if (cardsHost.Children.Count == 0)
                BuildOfficialDriverCard(cardsHost);
            long officialMs = officialSw.ElapsedMilliseconds;
            totalUiMs += officialMs;

            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu" || !ReferenceEquals(_gpuDriverCardsHost, cardsHost) || cardsHost == null || cardsHost.Parent == null || cardsHost.Children.Count >= 2)
                {
                    if (ReferenceEquals(_gpuDriverCardsQueuedHost, cardsHost)) _gpuDriverCardsQueuedHost = null;
                    return;
                }

                var exostenzaSw = System.Diagnostics.Stopwatch.StartNew();
                BuildExostenzaCard(cardsHost);
                long exostenzaMs = exostenzaSw.ElapsedMilliseconds;
                totalUiMs += exostenzaMs;
                if (ReferenceEquals(_gpuDriverCardsQueuedHost, cardsHost)) _gpuDriverCardsQueuedHost = null;
            }))
            {
                if (ReferenceEquals(_gpuDriverCardsQueuedHost, cardsHost)) _gpuDriverCardsQueuedHost = null;
            }
        }))
        {
            if (ReferenceEquals(_gpuDriverCardsQueuedHost, cardsHost)) _gpuDriverCardsQueuedHost = null;
        }
    }

    private void BuildOfficialDriverCard(StackPanel host)
    {
        var body = new StackPanel { Spacing = 10 };
        string installed = _gpuInfo?.DisplayVersion ?? "zjišťuji…";
        string latest = _gpuOfficialRelease?.Version ?? "nekontrolováno";

        _gpuOfficialText = new TextBlock
        {
            Text = $"Nainstalováno {installed} • Nejnovější {latest}",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        body.Children.Add(_gpuOfficialText);

        body.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric("Nainstalováno", installed, "Aktuální ovladač"),
            BuildDashboardMetric("Nejnovější", latest, "NVIDIA"),
            BuildDashboardMetric("Zdroj", "NVIDIA", "Oficiální zdroj", "SpankySuccessBrush"),
            BuildDashboardMetric("Stav", _gpuOfficialRelease == null ? "Neověřeno" : "Připraveno", "Ověření / stažení")));

        // Pair driver actions by workflow: verify/download, then install/source.
        // Never force four differently sized buttons onto one clipped row.
        var driverActions = new StackPanel { Spacing = 6, Tag = "gpu-official-actions" };
        var acquireActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        acquireActions.Children.Add(PrimaryQuickButton("Zkontrolovat", CheckGpuDriverUpdatesAsync));
        acquireActions.Children.Add(QuickButton("Stáhnout nejnovější", DownloadOfficialGpuDriverAsync));
        driverActions.Children.Add(acquireActions);
        var installActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        installActions.Children.Add(QuickButton("Nainstalovat stažený", InstallDownloadedGpuDriverAsync));
        installActions.Children.Add(QuickButton("Oficiální stránka", () => { if (_gpuInfo != null) GpuDriverService.OpenSource(GpuDriverService.GetOfficialPage(_gpuInfo)); return Task.CompletedTask; }));
        driverActions.Children.Add(installActions);
        body.Children.Add(driverActions);

        host.Children.Add(BuildSectionSurface("gpu", "Oficiální ovladač", "Kontrola • stažení • instalace", body));
    }

    private void BuildExostenzaCard(StackPanel host)
    {
        var body = new StackPanel { Spacing = 10 };
        string installed = _gpuInfo?.DisplayVersion ?? "zjišťuji…";
        string latest = _gpuExostenzaRelease?.Version ?? "nekontrolováno";
        string? pendingExostenza = GpuDriverService.TryGetPendingExostenzaVersion();
        bool gpuInstallerRunning = GpuDriverService.IsKnownGpuInstallerRunning();
        string state = pendingExostenza != null ? $"Instaluje se {pendingExostenza}" : gpuInstallerRunning ? "Instalátor běží" : "Připraveno";

        body.Children.Add(BuildDashboardMetricGrid(
            BuildDashboardMetric("Nainstalováno", installed, "Aktuální ovladač"),
            BuildDashboardMetric("Nejnovější", latest, "Exostenza"),
            BuildDashboardMetric("Zdroj", "Guru3D", "Komunitní", "SpankyWarningBrush"),
            BuildDashboardMetric("Stav", state, "Jedna aktivní instalace")));

        _gpuCommunityText = new TextBlock
        {
            Text = pendingExostenza != null
                ? $"Ověřuji stav Exostenza {pendingExostenza}…"
                : $"Nainstalováno: {installed} • Nejnovější: {latest} • Zdroj: Exostenza / Guru3D",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            Visibility = pendingExostenza != null ? Visibility.Visible : Visibility.Collapsed
        };
        TextBlock communityText = _gpuCommunityText;
        int pageGeneration = _navigationGeneration;
        body.Children.Add(communityText);

        if (pendingExostenza != null)
        {
            SafeTaskService.Forget(ReconcilePendingExostenzaCardAsync(), "drivers", "Exostenza install read-back");

            async Task ReconcilePendingExostenzaCardAsync()
            {
                CancellationToken windowToken = _windowLifetimeCts.Token;
                try
                {
                    string? reconciled = await GpuDriverService.ReconcilePendingExostenzaAsync(windowToken).ConfigureAwait(false);
                    if (windowToken.IsCancellationRequested || string.IsNullOrWhiteSpace(reconciled)) return;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (windowToken.IsCancellationRequested ||
                            pageGeneration != _navigationGeneration ||
                            _section != "gpu" ||
                            !ReferenceEquals(_gpuCommunityText, communityText))
                            return;
                        communityText.Text = reconciled;
                        communityText.Visibility = Visibility.Visible;
                    });
                }
                catch (OperationCanceledException) when (windowToken.IsCancellationRequested) { }
            }
        }

        body.Children.Add(new TextBlock
        {
            Text = "Community driver • před instalací se vytvoří restore point.",
            FontSize = 10.5,
            Foreground = UiBrush("SpankyWarningBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        string installLabel = pendingExostenza != null
            ? $"Instalace běží ({pendingExostenza})"
            : gpuInstallerRunning ? "GPU instalátor už běží" : "Nainstalovat Exostenza";
        var installExostenza = PrimaryQuickButton(installLabel, InstallExostenzaOneClickAsync);
        installExostenza.IsEnabled = pendingExostenza == null && !gpuInstallerRunning;
        row.Children.Add(installExostenza);
        row.Children.Add(QuickButton("Guru3D", () => { GpuDriverService.OpenSource(_gpuExostenzaRelease?.DetailsUrl ?? GpuDriverService.ExostenzaThreadUrl); return Task.CompletedTask; }));
        body.Children.Add(row);

        _gpuExostenzaCard = BuildSectionSurface("gpu", "Exostenza Edition", "Community NVIDIA driver • bod obnovení • ověření", body);
        _gpuExostenzaCard.Visibility = GpuDriverService.IsExostenzaCompatible(_gpuInfo) ? Visibility.Visible : Visibility.Collapsed;
        host.Children.Add(_gpuExostenzaCard);
    }


}
