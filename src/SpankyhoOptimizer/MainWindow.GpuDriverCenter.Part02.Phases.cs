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

    private void BuildExostenzaCardPhase(StackPanel host, StackPanel body, string? pendingExostenza, bool gpuInstallerRunning, TextBlock communityText, int pageGeneration)
    {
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
