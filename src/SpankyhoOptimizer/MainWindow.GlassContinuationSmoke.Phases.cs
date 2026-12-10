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

    private static async Task VerifyPopupProgressBoundsAsyncPhase()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var smokeField = typeof(App).GetField("<IsSmokeUi>k__BackingField", flags)!;
        var enabledField = typeof(UiMotionSettingsService).GetField("<Enabled>k__BackingField", flags)!;
        var systemField = typeof(UiMotionSettingsService).GetField("_systemAnimationsEnabled", flags)!;
        object? oldSmoke = smokeField.GetValue(null), oldEnabled = enabledField.GetValue(null), oldSystem = systemField.GetValue(null);
        IProgress<DesktopUpdateProgress>? progress = null;
        var finish = new TaskCompletionSource<DesktopUpdateCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var popup = new DesktopUpdateNotificationWindow("TEST", "Spankyho Optimizer", "15.4.733 - aktualizace",
            "Podrobnosti aktualizace na dvou radcich, aby se overilo, ze obsah a ovladaci prvky zustanou uvnitr okna.",
            (p, _) => { progress = p; return finish.Task; });
        Task? action = null;
        try
        {
            popup.ShowWithoutActivation(); await Task.Delay(100); action = InvokePopupPrimaryAsync(popup);
            // Keep the window off-screen but exercise production animation, not the smoke shortcut.
            smokeField.SetValue(null, false); enabledField.SetValue(null, true); systemField.SetValue(null, true);
            progress!.Report(new DesktopUpdateProgress(42, "Stahovani", "Podrobny prubeh aktualizace a informace o velikosti souboru, ktere potrebuji dva radky v notifikaci."));
            await Task.Delay(350);
            var animation = PopupField<Microsoft.UI.Xaml.Media.Animation.Storyboard>(popup, "_fillAnimation");
            if (animation.GetCurrentState() == Microsoft.UI.Xaml.Media.Animation.ClockState.Active)
            {
                // Off-screen rendering can throttle frames; verify the completed animation, not a wall-clock guess.
                var completed = new TaskCompletionSource<bool>();
                animation.Completed += (_, _) => completed.TrySetResult(true);
                using var animationDeadline = new System.Threading.CancellationTokenSource();
                var animationRace = await Task.WhenAny(completed.Task, Task.Delay(3000, animationDeadline.Token));
                animationDeadline.Cancel();
                if (animationRace != completed.Task)
                    throw new InvalidOperationException("Progress animation did not complete.");
            }
            var root = (FrameworkElement)popup.Content; root.UpdateLayout();
            var track = PopupField<Border>(popup, "_track");
            double expectedFillWidth = (track.ActualWidth - 2) * .42;
            double actualFillWidth = PopupField<Border>(popup, "_fill").ActualWidth;
            if (expectedFillWidth <= 0 || Math.Abs(actualFillWidth - expectedFillWidth) > 2)
                throw new InvalidOperationException($"Animated progress fill is incorrect: actual={actualFillWidth:F1} expected={expectedFillWidth:F1}.");
            if (track.ActualHeight != 26 || track.CornerRadius.TopLeft != 13 ||
                track.BorderThickness.Left != 1 ||
                ((SolidColorBrush)track.Background).Color != Windows.UI.Color.FromArgb(255, 20, 36, 24) ||
                ((SolidColorBrush)track.BorderBrush).Color != Windows.UI.Color.FromArgb(255, 48, 75, 54))
                throw new InvalidOperationException("Progress capsule no longer matches the green reference style.");
            foreach (string name in new[] { "_primary", "_secondary" })
            {
                var button = PopupField<Button>(popup, name);
                var point = button.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0, 0));
                if (button.ActualWidth <= 0 || button.ActualHeight <= 0 || point.Y < 0 || point.Y + button.ActualHeight > root.ActualHeight - 4)
                    throw new InvalidOperationException($"{name} clipped: top={point.Y:F1} height={button.ActualHeight:F1} window={root.ActualHeight:F1}");
                if (root.ActualHeight - point.Y - button.ActualHeight > 20)
                    throw new InvalidOperationException("Popup has unnecessary empty space below its buttons.");
            }
        }
        finally
        {
            smokeField.SetValue(null, oldSmoke); enabledField.SetValue(null, oldEnabled); systemField.SetValue(null, oldSystem);
            finish.TrySetResult(new DesktopUpdateCompletion("Ready", "Close")); if (action != null) await action; popup.Close();
        }
    }
}

