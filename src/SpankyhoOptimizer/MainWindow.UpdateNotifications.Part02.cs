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
    private void ShowExostenzaDesktopNotification(GpuDriverInfo gpu, DriverReleaseInfo release, int stackIndex)
    {
        var window = new DesktopUpdateNotificationWindow(
            "GPU Driver",
            "Exostenza Edition",
            $"RTX {release.Version} • aktuálně {gpu.DisplayVersion}",
            "Je dostupná novější community NVIDIA Exostenza verze. Optimizer balík stáhne, rozbalí a ověří setup.",
            (uiProgress, token) => ExostenzaDownloadPhaseAsync(release, uiProgress, token),
            stackIndex);

        TrackDesktopUpdateWindow(window);
        window.ShowWithoutActivation();
    }

    private void TrackDesktopUpdateWindow(DesktopUpdateNotificationWindow window)
    {
        _desktopUpdateNotifications.Add(window);
        window.Closed += (_, _) => _desktopUpdateNotifications.Remove(window);
    }

    internal async Task RunDesktopStatusNotificationSmokeAsync(bool visualPreview = false)
    {
        var window = new DesktopStatusNotificationWindow(
            "Hotovo \u2022 ov\u011b\u0159eno",
            "Stavov\u00e1 notifikace v oznamovac\u00ed oblasti. Nic se neaktivuje ani nem\u011bn\u00ed.",
            ActionFeedbackKind.Verified,
            visualPreview: visualPreview);
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult(true);
        window.ShowWithoutActivation();
        if (visualPreview)
        {
            // Render the popup itself for visual QA, then let the 7 s auto-hide close it.
            await Task.Delay(450);
            string dir = Path.Combine(LogService.Root, "visual-current");
            Directory.CreateDirectory(dir);
            await SaveVisualSnapshotAsync(window.PreviewElement, Path.Combine(dir, "status-popup.png"));
            LogService.Info("visual-qa", "VISUAL_STATUS_POPUP_CAPTURE_OK");
            await closed.Task;
            return;
        }
        await Task.Delay(250);
        if (!window.IsShownWithoutActivation())
            throw new InvalidOperationException("Status popup is not visible or lost its no-activate style.");
        if (window.PopupWidth <= 0 || window.PopupHeight <= 0)
            throw new InvalidOperationException($"Status popup has no measurable size ({window.PopupWidth}x{window.PopupHeight}).");
        if (window.HoldsForeground())
            throw new InvalidOperationException("Status popup took the foreground window.");
        await Task.Delay(300);
        if (window.HoldsForeground())
            throw new InvalidOperationException("Status popup took the foreground window after showing.");
        window.Close();
        using var closeDeadline = new System.Threading.CancellationTokenSource();
        var closeRace = await Task.WhenAny(closed.Task, Task.Delay(3000, closeDeadline.Token));
        closeDeadline.Cancel();
        if (closeRace != closed.Task)
            throw new InvalidOperationException("Status popup did not close.");
        LogService.Info("ui", $"DESKTOP_STATUS_NOTIFICATION_SMOKE_OK size={window.PopupWidth}x{window.PopupHeight}");
    }

    public async Task RunDesktopUpdateNotificationSmokeAsync(bool visualPreview = false, bool exostenzaPreview = false)
    {
        var window = new DesktopUpdateNotificationWindow(
            exostenzaPreview ? "Exostenza Edition" : "Spanky Update",
            exostenzaPreview ? "NVIDIA ovladač — simulace" : visualPreview ? "Nová aktualizace — simulace" : "Desktop update popup",
            visualPreview ? "SIMULACE" : "Smoke 15.4",
            visualPreview ? "Pouze náhled. Nic se nestahuje ani neinstaluje." : "Glass upozornění s reálným průběhem a tlačítky Stáhnout / Později.",
            async (progress, token) =>
            {
                for (int i = 0; i <= (visualPreview ? 48 : 100); i += (visualPreview ? 2 : 20))
                {
                    token.ThrowIfCancellationRequested();
                    progress.Report(new DesktopUpdateProgress(i, visualPreview ? "Stahuji aktualizaci…" : $"Testuji progress… {i} %", visualPreview ? $"{i / 48d * 61.4:0.0} / 61,4 MB — simulace" : $"{i * 1.7:0.0} MB"));
                    await Task.Delay(visualPreview ? 250 : 80, token);
                }
                if (visualPreview)
                {
                    progress.Report(new DesktopUpdateProgress(49, "Ověřuji stažený installer…", "Simulace kontroly SHA-256"));
                    await Task.Delay(1000, token);
                    return new DesktopUpdateCompletion("Aktualizace je připravená k instalaci.", "Nainstalovat", null,
                        "Pouze simulace — instalátor se nespustí.",
                        async (installProgress, installToken) =>
                        {
                            for (int percent = 50; percent <= 100; percent += 2)
                            {
                                installToken.ThrowIfCancellationRequested();
                                installProgress.Report(new DesktopUpdateProgress(percent, "Náhled instalace…", "SIMULACE — žádné změny systému"));
                                await Task.Delay(200, installToken);
                            }
                            await Task.Delay(1000, installToken);
                        });
                }
                return new DesktopUpdateCompletion("Smoke hotový.", "Zavřít", () => Task.CompletedTask, "Desktop glass updater OK");
            }, visualPreview: visualPreview);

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
