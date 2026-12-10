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

    private async Task RunRealDialogKeyboardInputSmokeAsyncPhase(int[] counters, Button origin, Grid overlay, Button secondary, Button primary, Button? close)
    {
        SendKeyboardKey(0x09);
        await Task.Delay(80);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), secondary))
            throw new InvalidOperationException("Real dialog Tab cycle did not return close -> secondary.");

        SendShiftTab();
        await Task.Delay(80);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), close))
            throw new InvalidOperationException("Real dialog Shift+Tab did not move secondary -> close.");

        if (!secondary.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Real dialog secondary could not regain focus before Enter.");
        await Task.Delay(30);
        SendKeyboardKey(0x0D);
        await Task.Delay(100);
        if (counters[0] != 1 || counters[1] != 0)
            throw new InvalidOperationException($"Real dialog focused-secondary Enter mismatch secondary={counters[0]} primary={counters[1]}.");

        if (!primary.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Real dialog primary could not receive focus before Enter.");
        await Task.Delay(30);
        SendKeyboardKey(0x0D);
        await Task.Delay(100);
        if (counters[1] != 1 || counters[0] != 1)
            throw new InvalidOperationException($"Real dialog focused-primary Enter mismatch secondary={counters[0]} primary={counters[1]}.");

        SendKeyboardKey(0x1B);
        await Task.Delay(100);
        if (counters[2] != 1)
            throw new InvalidOperationException($"Real dialog Escape accelerator count={counters[2]}, expected=1.");
        if (RootGrid.Children.Contains(overlay))
            throw new InvalidOperationException("Real dialog Escape did not remove the overlay.");

        await Task.Delay(120);
        object? restored = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(restored, origin))
            throw new InvalidOperationException("Dialog close did not restore focus to the invoking control.");

        RootGrid.Children.Remove(origin);

        LogService.Info("visual-qa",
            $"REAL_DIALOG_KEYBOARD_SMOKE_OK secondary={counters[0]} primary={counters[1]} escape={counters[2]} focusRestore=true");
    }
}
