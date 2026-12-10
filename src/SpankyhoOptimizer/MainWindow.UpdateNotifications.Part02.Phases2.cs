using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunDesktopUpdateNotificationSmokeAsyncPhase(bool visualPreview, DesktopUpdateNotificationWindow window)
    {
        TrackDesktopUpdateWindow(window);
        var closed = new TaskCompletionSource<bool>();
        window.Closed += (_, _) => closed.TrySetResult(true);
        IntPtr foregroundBefore = GetForegroundWindow();
        window.ShowWithoutActivation();
        if (visualPreview)
        {
            // Keep the interactive preview visible until the user closes it.
            SafeTaskService.Forget(window.StartAutomaticUpdateAsync(), "update", "Automatic update preview");
            await closed.Task;
            return;
        }
        await Task.Delay(180);
        IntPtr foregroundAfter = GetForegroundWindow();
        if (foregroundBefore != IntPtr.Zero && foregroundAfter != foregroundBefore)
            throw new InvalidOperationException("Updater popup changed the foreground window.");

        if (UseGlassChrome)
        {
            static void RequireTransparent(Microsoft.UI.Xaml.Media.Brush? brush, string name)
            {
                if (brush is not Microsoft.UI.Xaml.Media.SolidColorBrush solid || solid.Color.A != 0)
                    throw new InvalidOperationException($"{name} became opaque while updater popup was visible.");
            }

            RequireTransparent(RootGrid.Background, "RootGrid");
            RequireTransparent(_pageScroll.Background, "PageScroll");
            RequireTransparent(PageHost.Background, "PageHost");
            if (SystemBackdrop is not OptimizerGlassBackdrop backdrop || !backdrop.IsControllerReady)
                throw new InvalidOperationException("Main Optimizer acrylic controller dropped while updater popup was visible.");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(
                Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            var inactiveTitle = appWindow.TitleBar.InactiveBackgroundColor;
            var inactiveButton = appWindow.TitleBar.ButtonInactiveBackgroundColor;
            if ((inactiveTitle.HasValue && inactiveTitle.Value.A != 0) ||
                (inactiveButton.HasValue && inactiveButton.Value.A != 0))
                throw new InvalidOperationException("Inactive titlebar became opaque while updater popup was visible.");
        }

        await Task.Delay(470);
        window.Close();
    }
}
