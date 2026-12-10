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

    private static async Task VerifyPopupRetryAsyncPhase()
    {
        int downloads = 0, completions = 0;
        var finish = new TaskCompletionSource<DesktopUpdateCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var popup = MakeContinuationPopup((_, _) => ++downloads == 1
            ? Task.FromException<DesktopUpdateCompletion>(new InvalidOperationException("test failure")) : finish.Task);
        Task? pending = null;
        try
        {
            popup.ShowWithoutActivation(); await Task.Delay(80);
            await InvokePopupPrimaryAsync(popup);
            if (PopupField<TextBlock>(popup, "_status").Text != "Aktualizaci se nepoda\u0159ilo st\u00e1hnout.")
                throw new InvalidOperationException("Error label is corrupted: " + PopupField<TextBlock>(popup, "_status").Text);
            // Actual error state is red, never the normal green progress tone.
            var failed = ((SolidColorBrush)PopupField<TextBlock>(popup, "_percent").Foreground).Color;
            if (failed.R < 200 || failed.B > 190)
                throw new InvalidOperationException("Download failure still uses the normal progress accent.");
            if (!PopupField<Button>(popup, "_primary").IsEnabled) throw new InvalidOperationException("Retry remains disabled.");
            if (PopupField<TextBlock>(popup, "_detail").Visibility != Visibility.Visible)
                throw new InvalidOperationException("Compact popup hides the failure details.");
            pending = InvokePopupPrimaryAsync(popup);
            if (PopupField<TextBlock>(popup, "_detail").Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Compact popup still shows redundant progress details.");
            var retryAccent = ((SolidColorBrush)PopupField<TextBlock>(popup, "_percent").Foreground).Color;
            if (retryAccent != Windows.UI.Color.FromArgb(255, 83, 252, 24) ||
                ((SolidColorBrush)PopupField<TextBlock>(popup, "_status").Foreground).Color != Windows.UI.Color.FromArgb(255, 226, 238, 229) ||
                ((SolidColorBrush)PopupField<Border>(popup, "_fill").Background).Color != Windows.UI.Color.FromArgb(255, 83, 252, 24))
                throw new InvalidOperationException("Retry did not restore green progress and neutral status text.");
            await InvokePopupPrimaryAsync(popup);
            if (downloads != 2) throw new InvalidOperationException("Double click duplicated the download.");
            finish.SetResult(new DesktopUpdateCompletion("Ready", "Install", () => { completions++; return Task.CompletedTask; }));
            await pending; await InvokePopupPrimaryAsync(popup); await InvokePopupPrimaryAsync(popup);
            if (completions != 1) throw new InvalidOperationException("Completion action was not exactly once.");
            int automaticDownloads = 0, automaticInstalls = 0;
            var automatic = MakeContinuationPopup((_, _) =>
            {
                automaticDownloads++;
                return Task.FromResult(new DesktopUpdateCompletion("Ready", "Install", null, null,
                    (p, _) => { automaticInstalls++; p.Report(new DesktopUpdateProgress(98, "Installing")); return Task.CompletedTask; }));
            });
            try
            {
                await automatic.StartAutomaticUpdateAsync();
                await automatic.StartAutomaticUpdateAsync();
                if (automaticDownloads != 1 || automaticInstalls != 1)
                    throw new InvalidOperationException("Automatic update needs confirmation or starts more than once.");
            }
            finally { automatic.Close(); }
        }
        finally { finish.TrySetResult(new DesktopUpdateCompletion("Ready", "Close")); if (pending != null) await pending; popup.Close(); }
    }
}

