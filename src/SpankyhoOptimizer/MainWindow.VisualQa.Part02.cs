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
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    private bool ActivateKeyboardInputWindow()
    {
        IntPtr foreground = GetForegroundWindow();
        uint currentThread = GetCurrentThreadId();
        uint foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, IntPtr.Zero);
        bool attached = foregroundThread != 0 && foregroundThread != currentThread &&
                        AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            if (!SetForegroundWindow(_windowHandle))
                return false;
        }
        finally
        {
            if (attached)
                AttachThreadInput(currentThread, foregroundThread, false);
        }

        return GetForegroundWindow() == _windowHandle;
    }

    private static void SendKeyboardKey(ushort virtualKey)
    {
        const uint InputKeyboard = 1;
        const uint KeyUp = 0x0002;
        var inputs = new[]
        {
            new KeyboardInputPacket
            {
                Type = InputKeyboard,
                Data = new KeyboardInputUnion
                {
                    Keyboard = new KeyboardInput { VirtualKey = virtualKey }
                }
            },
            new KeyboardInputPacket
            {
                Type = InputKeyboard,
                Data = new KeyboardInputUnion
                {
                    Keyboard = new KeyboardInput { VirtualKey = virtualKey, Flags = KeyUp }
                }
            }
        };

        uint sent = SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<KeyboardInputPacket>());
        if (sent != inputs.Length)
            throw new InvalidOperationException($"SendInput sent {sent}/{inputs.Length} keyboard packets.");
    }

    private static void SendShiftTab()
    {
        const uint InputKeyboard = 1;
        const uint KeyUp = 0x0002;
        const ushort Shift = 0x10;
        const ushort Tab = 0x09;
        var inputs = new[]
        {
            new KeyboardInputPacket { Type = InputKeyboard, Data = new KeyboardInputUnion { Keyboard = new KeyboardInput { VirtualKey = Shift } } },
            new KeyboardInputPacket { Type = InputKeyboard, Data = new KeyboardInputUnion { Keyboard = new KeyboardInput { VirtualKey = Tab } } },
            new KeyboardInputPacket { Type = InputKeyboard, Data = new KeyboardInputUnion { Keyboard = new KeyboardInput { VirtualKey = Tab, Flags = KeyUp } } },
            new KeyboardInputPacket { Type = InputKeyboard, Data = new KeyboardInputUnion { Keyboard = new KeyboardInput { VirtualKey = Shift, Flags = KeyUp } } }
        };
        uint sent = SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<KeyboardInputPacket>());
        if (sent != inputs.Length)
            throw new InvalidOperationException($"SendInput Shift+Tab sent {sent}/{inputs.Length} packets.");
    }

    private async Task RunRealDialogKeyboardInputSmokeAsync()
    {
        int secondaryActivations = 0;
        int primaryActivations = 0;
        int escapeActivations = 0;

        var origin = new Button
        {
            Content = "Dialog focus restore origin",
            Width = 180,
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4)
        };
        EnsureAccessibleButton(origin, "Dialog focus restore origin");
        Canvas.SetZIndex(origin, 19994);
        RootGrid.Children.Add(origin);
        if (!origin.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog focus restore origin could not receive focus.");
        await Task.Delay(30);

        var overlay = CreateDialogOverlay(19995);
        var card = CreateDialogCard(520, 460, z: 36);
        var actions = DialogActions();
        var secondary = StyledDialogButton("Zrušit", false, () =>
        {
            secondaryActivations++;
            return Task.CompletedTask;
        });
        var primary = StyledDialogButton("Použít", true, () =>
        {
            primaryActivations++;
            return Task.CompletedTask;
        });
        actions.Children.Add(secondary);
        actions.Children.Add(primary);
        card.Child = actions;

        Button? close = MountDialog(overlay, card, () =>
        {
            escapeActivations++;
            UnmountDialog(overlay);
        });

        if (close == null)
            throw new InvalidOperationException("Real dialog keyboard smoke close button missing.");

        SetForegroundWindow(_windowHandle);
        await Task.Delay(80);

        if (!secondary.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Real dialog secondary button could not receive focus.");
        await Task.Delay(30);

        SendKeyboardKey(0x09);
        await Task.Delay(80);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), primary))
            throw new InvalidOperationException("Real dialog Tab did not move secondary -> primary.");

        SendKeyboardKey(0x09);
        await Task.Delay(80);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), close))
            throw new InvalidOperationException("Real dialog Tab did not move primary -> close.");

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
        if (secondaryActivations != 1 || primaryActivations != 0)
            throw new InvalidOperationException($"Real dialog focused-secondary Enter mismatch secondary={secondaryActivations} primary={primaryActivations}.");

        if (!primary.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Real dialog primary could not receive focus before Enter.");
        await Task.Delay(30);
        SendKeyboardKey(0x0D);
        await Task.Delay(100);
        if (primaryActivations != 1 || secondaryActivations != 1)
            throw new InvalidOperationException($"Real dialog focused-primary Enter mismatch secondary={secondaryActivations} primary={primaryActivations}.");

        SendKeyboardKey(0x1B);
        await Task.Delay(100);
        if (escapeActivations != 1)
            throw new InvalidOperationException($"Real dialog Escape accelerator count={escapeActivations}, expected=1.");
        if (RootGrid.Children.Contains(overlay))
            throw new InvalidOperationException("Real dialog Escape did not remove the overlay.");

        await Task.Delay(120);
        object? restored = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(restored, origin))
            throw new InvalidOperationException("Dialog close did not restore focus to the invoking control.");

        RootGrid.Children.Remove(origin);

        LogService.Info("visual-qa",
            $"REAL_DIALOG_KEYBOARD_SMOKE_OK secondary={secondaryActivations} primary={primaryActivations} escape={escapeActivations} focusRestore=true");
    }

    private async Task RunNestedDialogFocusRestoreSmokeAsync()
    {
        var origin = new Button
        {
            Content = "Nested focus origin",
            Width = 160,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 40, 4, 4)
        };
        EnsureAccessibleButton(origin, "Nested focus origin");
        Canvas.SetZIndex(origin, 19990);
        RootGrid.Children.Add(origin);

        if (!origin.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Nested focus origin could not receive focus.");
        await Task.Delay(30);

        var overlayA = CreateDialogOverlay(19991);
        var cardA = CreateDialogCard(500, 440, z: 36);
        var actionsA = DialogActions();
        var primaryA = StyledDialogButton("Dialog A", true, () => Task.CompletedTask);
        actionsA.Children.Add(primaryA);
        cardA.Child = actionsA;
        MountDialog(overlayA, cardA, () => UnmountDialog(overlayA));
        await Task.Delay(100);
        if (!primaryA.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog A primary could not receive focus.");
        await Task.Delay(50);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), primaryA))
            throw new InvalidOperationException("Dialog A primary did not retain focus before opening dialog B.");

        var overlayB = CreateDialogOverlay(19992);
        var cardB = CreateDialogCard(480, 420, z: 36);
        var actionsB = DialogActions();
        var primaryB = StyledDialogButton("Dialog B", true, () => Task.CompletedTask);
        actionsB.Children.Add(primaryB);
        cardB.Child = actionsB;
        MountDialog(overlayB, cardB, () => UnmountDialog(overlayB));
        if (!primaryB.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog B primary could not receive focus.");
        await Task.Delay(40);

        UnmountDialog(overlayB);
        await Task.Delay(100);
        object? afterB = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(afterB, primaryA))
            throw new InvalidOperationException("Closing nested dialog B did not restore focus to dialog A.");

        UnmountDialog(overlayA);
        await Task.Delay(100);
        object? afterA = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(afterA, origin))
            throw new InvalidOperationException("Closing dialog A did not restore focus to the original control.");

        RootGrid.Children.Remove(origin);
        LogService.Info("visual-qa", "NESTED_DIALOG_FOCUS_RESTORE_OK");
    }
}
