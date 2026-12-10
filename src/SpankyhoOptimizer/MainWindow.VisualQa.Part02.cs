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
        var counters = new int[3];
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

        var (overlay, secondary, primary, close) = RunRealDialogSetupPhase(counters);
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

        await RunRealDialogKeyboardInputSmokeAsyncPhase(counters, origin, overlay, secondary, primary, close);
    }

    private async Task RunNestedDialogFocusRestoreSmokeAsync()
    {
        await RunNestedDialogFocusRestoreSmokeAsyncPhase();
    }
}
