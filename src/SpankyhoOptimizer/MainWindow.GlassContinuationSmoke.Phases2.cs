using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunGlassContinuationChecksAsyncPhase(Func<string, Func<Task>, Task> check)
    {
        await check("popup-uses-opaque-surface", async () =>
        {
            var popup = MakeContinuationPopup((_, _) => Task.FromResult(new DesktopUpdateCompletion("Ready", "Close")));
            try
            {
                if (popup.SystemBackdrop != null)
                    throw new InvalidOperationException("Updater popup still owns a system backdrop.");
                if (popup.Content is not Grid root || root.Background is not SolidColorBrush rootBrush || rootBrush.Color.A != 255)
                    throw new InvalidOperationException("Updater root is not opaque.");
                popup.ShowWithoutActivation(); await Task.Delay(180);
                if (root.Children.Count == 0 || root.Children[0] is not Border card ||
                    card.Background is not SolidColorBrush cardBrush || cardBrush.Color.A != 255)
                    throw new InvalidOperationException("Updater card is not opaque.");
            }
            finally { popup.Close(); }
        });
        await check("popup-czech-download-labels", VerifyPopupCzechLabelsAsync);
        await check("popup-error-retry-and-double-click", VerifyPopupRetryAsync);
        await check("popup-respects-disabled-motion", VerifyPopupReducedMotionAsync);
        await check("popup-progress-buttons-inside-window", VerifyPopupProgressBoundsAsync);
        await check("popup-rounded-window-region", async () =>
        {
            var popup = MakeContinuationPopup((_, _) => Task.FromResult(new DesktopUpdateCompletion("Ready", "Close")));
            try
            {
                popup.ShowWithoutActivation(); await Task.Delay(100);
                if (!NativeTitleBarService.VerifyRoundedGlassRegion(WinRT.Interop.WindowNative.GetWindowHandle(popup), out string detail))
                    throw new InvalidOperationException("Popup still has rectangular native frame: " + detail);
            }
            finally { popup.Close(); }
        });
    }
}
