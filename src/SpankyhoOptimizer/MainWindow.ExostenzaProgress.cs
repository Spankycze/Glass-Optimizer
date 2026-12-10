using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task RunExostenzaInstallPopupAsync(bool dryRun = false)
    {
        using var cts = new CancellationTokenSource();
        var exoState = new ExostenzaProgressState();
        var overlay = CreateDialogOverlay(12500);
        var card = CreateDialogCard(600, 680, z: 36);
        var root = new StackPanel { Spacing = 16 };
        root.Children.Add(CreateDialogHeader("Exostenza Edition", "Community NVIDIA driver — one-click instalace"));
        root.Children.Add(new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = UiBrush("SpankyWarningBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14),
            Child = new TextBlock
            {
                Text = "Neoficiální de-bloated balík z Guru3D. Optimizer ho stáhne, rozbalí, vytvoří bod obnovení a spustí setup.exe.",
                Foreground = TextPrimaryBrush(),
                TextWrapping = TextWrapping.Wrap
            }
        });
        var status = new TextBlock { Text = "Kontroluji nejnovější Exostenza verzi…", FontSize = 13.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap };
        var percent = new TextBlock { Text = "0 %", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), HorizontalAlignment = HorizontalAlignment.Right };
        root.Children.Add(status); root.Children.Add(percent);
        var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = DialogInnerSurfaceBrush(), HorizontalAlignment = HorizontalAlignment.Stretch };
        var fill = new Border { Width = 0, Height = 8, CornerRadius = new CornerRadius(4), Background = ProgressBrush(), HorizontalAlignment = HorizontalAlignment.Left };
        track.Child = fill; root.Children.Add(track);
        var detail = new TextBlock { Text = "", FontSize = 12, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap };
        root.Children.Add(detail);
        void ClosePopup()
        {
            if (exoState.PopupClosed) return;
            exoState.PopupClosed = true;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            UnmountDialog(overlay);
        }

        card.Child = root;
        var topClose = MountDialog(overlay, card, ClosePopup);

        void SetProgress(int value, string text)
        {
            if (exoState.PopupClosed) return;
            value = Math.Clamp(value, 0, 100);
            if (value != exoState.PreviousPercent)
            {
                double width = track.ActualWidth > 0 ? track.ActualWidth : 520;
                fill.Width = width * value / 100d;
                percent.Text = value + " %";
                exoState.PreviousPercent = value;
            }
            if (!string.Equals(exoState.PreviousStatus, text, StringComparison.Ordinal))
            {
                status.Text = text;
                exoState.PreviousStatus = text;
            }
        }
        try
        {
            await RunExostenzaInstallFlowAsync(exoState, dryRun, cts, overlay, detail, SetProgress);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            LogService.Info("drivers", "Exostenza install popup cancelled by user.");
        }
        catch (Exception ex)
        {
            LogService.Error("Exostenza one-click install failed", ex);
            if (!exoState.PopupClosed)
            {
                status.Text = "Instalace Exostenza selhala.";
                detail.Text = ex.Message;
                percent.Text = "CHYBA";
            }
        }
    }
}
public sealed partial class MainWindow
{
    public async Task RunExostenzaUiSmokeAsync()
    {
        await RunExostenzaInstallPopupAsync(true);
        await Task.Delay(250);
    }
}
