using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    // User selecting an already active fixed palette must not rebuild the whole
    // shell, invalidate twenty page caches or write the same registry value.
    // System theme is deliberately excluded: reselecting it can re-read a new
    // Windows light/dark preference. Explicit reset/QA still call ChangeThemeAsync.
    private Task SelectThemePreviewAsync(AppThemePreference preference)
    {
        if (preference == _themePreference && preference != AppThemePreference.System)
            return Task.CompletedTask;
        return ChangeThemeAsync(preference);
    }

    // Shared by the real Settings button and a strictly isolated UI smoke.
    // The caller provides the verified persistence backend and a guarded
    // visual update: tests never read/write the user's motion.txt setting.
    private Button BuildVerifiedMotionResetButton(
        ToggleSwitch motion,
        Func<bool> read,
        Action<bool> write,
        Action<bool> showVerifiedState,
        Func<Exception, Task> showError)
    {
        Button button = QuickButton("Obnovit výchozí animace", async () =>
        {
            if (!motion.IsEnabled) return;
            try
            {
                if (!read()) write(true);
                bool verified = read();
                if (!verified)
                    throw new InvalidOperationException("Obnovu animací se nepodařilo ověřit.");
                showVerifiedState(verified);
            }
            catch (Exception ex)
            {
                await showError(ex);
            }
        });
        // Keep a stable assistive-technology action name even while QuickButton
        // temporarily displays "Pracuji…" during an asynchronous operation.
        AutomationProperties.SetName(button, "Obnovit výchozí animace");
        AutomationProperties.SetHelpText(button, "Zapne výchozí animace rozhraní. Barevný Glass vzhled se nemění.");
        return button;
    }

    private async Task BuildDeferredSettingsBodyAsync(StackPanel root, int generation)
    {
        if (await BuildDeferredSettingsStage0Async(root, generation)) return;
        if (await BuildDeferredSettingsStage1Async(root, generation)) return;
        if (await BuildDeferredSettingsStage2Async(root, generation)) return;
    }

    private Task<bool> RunLowPrioritySettingsStageAsync(string stage, StackPanel root, int generation, Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration ||
                _section != "settings" ||
                !ReferenceEquals(root, _settingsDeferredBody))
            {
                tcs.TrySetResult(false);
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                action();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                LogService.Error("settings", $"Deferred settings stage failed: {stage}", ex);
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);
        return tcs.Task;
    }
}
