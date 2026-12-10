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
    // Only called by the explicit glass-stability test. No production polling or network access.
    private async Task RunGlassContinuationChecksAsync(Func<string, Func<Task>, Task> check)
    {
        await check("native-card-detach-reload-lifetime", VerifyGlassCardDetachReloadAsync);
        await check("closed-popup-releases-native-card", VerifyPopupNativeDetachAsync);
        await check("native-card-retains-active-material", async () =>
        {
            var card = CreateNativeGlassElement(new CornerRadius(22));
            card.Width = 160; card.Height = 100;
            RootGrid.Children.Add(card);
            try { await Task.Delay(180); await VerifyElementActiveMaterialAsync(card); }
            finally { RootGrid.Children.Remove(card); }
        });
        await RunGlassContinuationChecksAsyncPhase(check);
    }


    private static DesktopUpdateNotificationWindow MakeContinuationPopup(
        Func<IProgress<DesktopUpdateProgress>, System.Threading.CancellationToken, Task<DesktopUpdateCompletion>> action) =>
        new("TEST", "Spankyho Optimizer", "15.4.733", "Testovaci aktualizace. Zadny soubor se nestahuje.", action);

    private static T PopupField<T>(DesktopUpdateNotificationWindow popup, string name) =>
        (T)(typeof(DesktopUpdateNotificationWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(popup) ?? throw new InvalidOperationException("Missing popup field " + name));
    private static Task InvokePopupPrimaryAsync(DesktopUpdateNotificationWindow popup) =>
        (Task)typeof(DesktopUpdateNotificationWindow).GetMethod("OnPrimaryAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(popup, null)!;

    private static void CollectBackdropElements(DependencyObject parent, List<SystemBackdropElement> result)
    {
        if (parent is SystemBackdropElement element) result.Add(element);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            CollectBackdropElements(VisualTreeHelper.GetChild(parent, i), result);
    }

    private static async Task VerifyElementActiveMaterialAsync(SystemBackdropElement element)
    {
        var backdrop = element.SystemBackdrop ?? throw new InvalidOperationException("Element has no backdrop.");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var config = backdrop.GetType().GetField("_defaultConfiguration", flags)?.GetValue(backdrop) as SystemBackdropConfiguration;
        var controller = backdrop.GetType().GetField("_controller", flags)?.GetValue(backdrop) as DesktopAcrylicController;
        if (config == null || controller == null)
            throw new InvalidOperationException("Element still uses default focus-sensitive material instead of the independent active policy: " + backdrop.GetType().Name);
        bool active = config.IsInputActive;
        try
        {
            config.IsInputActive = true; await Task.Delay(100);
            if (controller.State != SystemBackdropState.Active) throw new InvalidOperationException("No active acrylic baseline: " + controller.State);
            config.IsInputActive = false; await Task.Delay(100);
            if (controller.State != SystemBackdropState.Active) throw new InvalidOperationException("Element fell back on focus loss: " + controller.State);
        }
        finally { config.IsInputActive = active; }
    }

    private static async Task VerifyPopupCzechLabelsAsync()
    {
        var finish = new TaskCompletionSource<DesktopUpdateCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var popup = MakeContinuationPopup((_, _) => finish.Task);
        Task? action = null;
        try
        {
            popup.ShowWithoutActivation(); await Task.Delay(80);
            action = InvokePopupPrimaryAsync(popup);
            if (!Equals(PopupField<Button>(popup, "_secondary").Content, "Zru\u0161it"))
                throw new InvalidOperationException("Cancel label is corrupted: " + PopupField<Button>(popup, "_secondary").Content);
            if (PopupField<TextBlock>(popup, "_status").Text != "P\u0159ipravuji stahov\u00e1n\u00ed\u2026")
                throw new InvalidOperationException("Preparing-download status is corrupted.");
            finish.TrySetResult(new DesktopUpdateCompletion("Ready", "Install"));
            await action;
            if (!Equals(PopupField<Button>(popup, "_secondary").Content, "Zav\u0159\u00edt"))
                throw new InvalidOperationException("Close label is corrupted.");
        }
        finally { finish.TrySetResult(new DesktopUpdateCompletion("Ready", "Close")); if (action != null) await action; popup.Close(); }
    }

    private static async Task VerifyPopupRetryAsync()
    {
        await VerifyPopupRetryAsyncPhase();
    }

    private static Task VerifyPopupReducedMotionAsync()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var smokeField = typeof(App).GetField("<IsSmokeUi>k__BackingField", flags)!;
        var enabledField = typeof(UiMotionSettingsService).GetField("<Enabled>k__BackingField", flags)!;
        object? oldSmoke = smokeField.GetValue(null), oldEnabled = enabledField.GetValue(null);
        var popup = MakeContinuationPopup((_, _) => Task.FromResult(new DesktopUpdateCompletion("Ready", "Close")));
        var visual = ElementCompositionPreview.GetElementVisual((UIElement)popup.Content);
        try
        {
            // Only change in-memory test flags. Do not write the user's motion preference.
            smokeField.SetValue(null, false); enabledField.SetValue(null, false);
            visual.Opacity = 1f;
            typeof(DesktopUpdateNotificationWindow).GetMethod("RunEntranceAnimation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(popup, null);
            if (visual.Opacity < .999f) throw new InvalidOperationException("Popup fades even though animations are disabled.");
        }
        finally
        {
            smokeField.SetValue(null, oldSmoke); enabledField.SetValue(null, oldEnabled);
            visual.StopAnimation("Opacity"); visual.Opacity = 1f; popup.Close();
        }
        return Task.CompletedTask;
    }

    private static async Task VerifyPopupProgressBoundsAsync()
    {
        await VerifyPopupProgressBoundsAsyncPhase();
    }
}
