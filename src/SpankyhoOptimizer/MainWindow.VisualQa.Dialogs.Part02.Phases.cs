using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class KeyboardActivationSmokeState
    {
        internal int QuickActivations { get; set; }
        internal int DialogActivations { get; set; }
        internal int ToggleActivations { get; set; }
        internal TaskCompletionSource<bool> QuickRelease { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> DialogRelease { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task RunKeyboardActivationChecksAsync(KeyboardActivationSmokeState state, Button quick, Button dialog, ToggleSwitch toggle)
    {
        if (!ActivateKeyboardInputWindow())
            throw new InvalidOperationException("Keyboard smoke window could not become foreground before SendInput.");
        await Task.Delay(80);

        if (!await FocusControlAsync(quick))
            throw new InvalidOperationException("QuickButton could not receive focus.");

        SendKeyboardKey(0x09);
        if (!await WaitForFocusAsync(dialog))
        {
            object? focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
            string focusedName = focused is FrameworkElement element
                ? Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(element)
                : string.Empty;
            throw new InvalidOperationException(
                $"Tab did not move focus QuickButton -> StyledDialogButton; focused={focused?.GetType().Name ?? "null"}, name={focusedName}, foreground={GetForegroundWindow()}, window={_windowHandle}.");
        }

        SendKeyboardKey(0x09);
        if (!await WaitForFocusAsync(toggle))
            throw new InvalidOperationException("Tab did not move focus StyledDialogButton -> ToggleSwitch.");

        SendKeyboardKey(0x09);
        if (!await WaitForFocusAsync(quick))
            throw new InvalidOperationException("Tab cycle did not return focus ToggleSwitch -> QuickButton.");

        SendShiftTab();
        if (!await WaitForFocusAsync(toggle))
            throw new InvalidOperationException("Shift+Tab did not move focus QuickButton -> ToggleSwitch.");

        if (!await FocusControlAsync(quick))
            throw new InvalidOperationException("QuickButton could not regain focus after Tab traversal.");
        await Task.Delay(30);
        SendKeyboardKey(0x0D);
        for (int i = 0; i < 20 && state.QuickActivations == 0; i++)
            await Task.Delay(10);
        if (state.QuickActivations != 1)
            throw new InvalidOperationException("QuickButton first activation did not start.");

        SendKeyboardKey(0x0D);
        await Task.Delay(80);
        if (state.QuickActivations != 1)
            throw new InvalidOperationException($"QuickButton double-Enter guard count={state.QuickActivations}, expected=1.");
        if (!await WaitForFocusAsync(quick))
            throw new InvalidOperationException("QuickButton lost focus while guarded async action was running.");

        state.QuickRelease.TrySetResult(true);
        state.QuickRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!await FocusControlAsync(quick))
            throw new InvalidOperationException("QuickButton could not regain focus before Space.");
        for (int i = 0; i < 20 && state.QuickActivations < 2; i++)
        {
            SendKeyboardKey(0x20);
            await Task.Delay(20);
        }
        if (state.QuickActivations != 2)
            throw new InvalidOperationException($"QuickButton guard did not release for Space activation count={state.QuickActivations}, expected=2.");
        state.QuickRelease.TrySetResult(true);
        await Task.Delay(30);

        if (!await FocusControlAsync(dialog))
            throw new InvalidOperationException("StyledDialogButton could not receive focus.");
        await Task.Delay(30);
        SendKeyboardKey(0x0D);
        for (int i = 0; i < 20 && state.DialogActivations == 0; i++)
            await Task.Delay(10);
        if (state.DialogActivations != 1)
            throw new InvalidOperationException("Dialog first activation did not start.");

        SendKeyboardKey(0x0D);
        await Task.Delay(80);
        if (state.DialogActivations != 1)
            throw new InvalidOperationException($"Dialog double-Enter guard count={state.DialogActivations}, expected=1.");
        if (!await WaitForFocusAsync(dialog))
            throw new InvalidOperationException("Dialog button lost focus while guarded async action was running.");

        state.DialogRelease.TrySetResult(true);
        state.DialogRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!await FocusControlAsync(dialog))
            throw new InvalidOperationException("StyledDialogButton could not regain focus after guarded action.");
        for (int i = 0; i < 20 && state.DialogActivations < 2; i++)
        {
            SendKeyboardKey(0x0D);
            await Task.Delay(20);
        }
        if (state.DialogActivations != 2)
            throw new InvalidOperationException($"Dialog guard did not release for next activation count={state.DialogActivations}, expected=2.");
        state.DialogRelease.TrySetResult(true);
        await Task.Delay(30);

        if (!await FocusControlAsync(toggle))
            throw new InvalidOperationException("ToggleSwitch could not receive focus.");
        await Task.Delay(30);
        SendKeyboardKey(0x20);
        await Task.Delay(100);
        if (!toggle.IsOn || state.ToggleActivations != 1)
            throw new InvalidOperationException($"Toggle Space activation state={toggle.IsOn} count={state.ToggleActivations}, expected=True/1.");

        LogService.Info("visual-qa",
            $"KEYBOARD_ACTIVATION_SMOKE_OK quick={state.QuickActivations} dialog={state.DialogActivations} toggle={state.ToggleActivations}");
    }
}

