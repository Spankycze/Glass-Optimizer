using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static readonly JsonSerializerOptions GlassReportOptions = new() { WriteIndented = true };
    // Explicit smoke only. No timers, reflection, or reports on the normal startup path.
    internal async Task RunGlassStabilitySmokeAsync()
    {
        var results = new List<object>();
        var failures = new List<string>();
        await CheckGlassNativeCardCases(results, failures);
        await CheckGlassShadowGradientCases(results, failures);
        await CheckGlassAcrylicInventoryCases(results, failures);
        await CheckGlassTitlebarCases(results, failures);
        await CheckGlassPopupLifecycleCases(results, failures);
        await RunVisibleGlassCaptureIfRequestedAsync();

        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "SpankyhoOptimizer", "glass-stability-smoke.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
        {
            version = typeof(MainWindow).Assembly.GetName().Version?.ToString(),
            utc = DateTime.UtcNow, passed = failures.Count == 0, results
        }, GlassReportOptions));
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(" | ", failures));
    }

    private static async Task VerifyAcrylicFocusTransitionAsync(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var backdrop = window.SystemBackdrop ?? throw new InvalidOperationException("No backdrop.");
        var controller = backdrop.GetType().GetField("_controller", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(backdrop) as DesktopAcrylicController
            ?? throw new InvalidOperationException("No connected acrylic controller.");
        var config = backdrop.GetType().GetField("_defaultConfiguration", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(backdrop) as SystemBackdropConfiguration
            ?? throw new InvalidOperationException("Default configuration was not captured from the connected target.");
        bool original = config.IsInputActive;
        try
        {
            config.IsInputActive = true;
            await Task.Delay(100);
            if (controller.State != SystemBackdropState.Active)
                throw new InvalidOperationException("Active acrylic baseline unavailable: " + controller.State);
            // Reproduce the actual default policy update made by WinUI on focus loss.
            config.IsInputActive = false;
            await Task.Delay(100);
            if (controller.State != SystemBackdropState.Active)
                throw new InvalidOperationException("Focus loss switched the existing controller to " + controller.State);
        }
        finally { config.IsInputActive = original; }
    }

    private static async Task VerifyClosedPopupCompletionAsync()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<DesktopUpdateCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        var popup = new DesktopUpdateNotificationWindow("Test", "Late completion", "Smoke", "No network activity.",
            (_, token) => { captured = token; entered.TrySetResult(true); return finish.Task; });
        popup.ShowWithoutActivation();
        await Task.Delay(100);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var method = typeof(DesktopUpdateNotificationWindow).GetMethod("OnPrimaryAsync", flags)!;
        var status = (TextBlock)typeof(DesktopUpdateNotificationWindow).GetField("_status", flags)!.GetValue(popup)!;
        Task action = (Task)method.Invoke(popup, null)!;
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        string before = status.Text;
        popup.Close();
        if (!captured.IsCancellationRequested) throw new InvalidOperationException("Close did not cancel the operation.");
        finish.SetResult(new DesktopUpdateCompletion("LATE_RESULT_MUST_BE_IGNORED", "Install", () => Task.CompletedTask));
        await action.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(50);
        if (!string.Equals(before, status.Text, StringComparison.Ordinal))
            throw new InvalidOperationException("A completed download mutated a closed popup: " + status.Text);
    }
}
