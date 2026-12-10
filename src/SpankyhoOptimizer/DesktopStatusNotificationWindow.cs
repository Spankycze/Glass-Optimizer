using System;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

internal sealed partial class DesktopStatusNotificationWindow : Window
{
    private const int WindowWidth = 420;
    private const int SwShowNoActivate = 4;
    private const int AutoHideMs = 7000;
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private readonly DispatcherTimer _autoHide;
    private readonly int _stackIndex;
    private readonly bool _visualPreview;
    private readonly PopupChromeState _chrome = new();
    private bool _closed;

    internal int PopupWidth { get; private set; }
    internal int PopupHeight { get; private set; }
    internal UIElement PreviewElement => (UIElement)Content;

    public DesktopStatusNotificationWindow(
        string title,
        string body,
        ActionFeedbackKind kind,
        int stackIndex = 0,
        bool visualPreview = false)
    {
        _stackIndex = Math.Max(0, stackIndex);
        _visualPreview = visualPreview;
        Title = "Glass Optimizer";
        ExtendsContentIntoTitleBar = true;
        (string glyph, Windows.UI.Color accent) = kind switch
        {
            ActionFeedbackKind.Verified => ("\uE73E", Windows.UI.Color.FromArgb(255, 108, 203, 124)),
            ActionFeedbackKind.RestartRequired => ("\uE777", Windows.UI.Color.FromArgb(255, 240, 190, 90)),
            ActionFeedbackKind.Unsupported => ("\uE7BA", Windows.UI.Color.FromArgb(255, 240, 190, 90)),
            ActionFeedbackKind.Failed => ("\uEA39", Windows.UI.Color.FromArgb(255, 251, 130, 133)),
            ActionFeedbackKind.Applied => ("\uE73E", Windows.UI.Color.FromArgb(255, 108, 203, 124)),
            _ => ("\uE946", Windows.UI.Color.FromArgb(255, 150, 190, 240))
        };

        var (root, card, row) = BuildStatusNotificationShell();
        BuildStatusNotificationTextPhase(row, title, body, glyph, accent);
        _autoHide = BuildStatusNotificationClosePhase(root, card, row);
    }

    public void ShowWithoutActivation()
    {
        try
        {
            ConfigureWindow();
            var hwnd = WindowNative.GetWindowHandle(this);
            WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow.GetFromWindowId(id).Show(false);
            _autoHide.Start();
        }
        catch (Exception initialEx)
        {
            // Native no-activate fallback: feedback popups must never steal focus.
            try
            {
                var hwnd = WindowNative.GetWindowHandle(this);
                ShowWindow(hwnd, SwShowNoActivate);
                _autoHide.Start();
            }
            catch (Exception fallbackEx)
            {
                LogService.Error("ui", "Status popup fallback failed: " + initialEx.Message, fallbackEx);
            }
        }
    }

    internal bool IsShownWithoutActivation()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            return DesktopPopupWindowFrame.HasNoActivateStyle(hwnd) &&
                   IsWindowVisible(hwnd) && _chrome.Height > 0;
        }
        catch (Exception ex)
        {
            LogService.Error("ui", "Status popup visibility probe failed", ex);
            return false;
        }
    }

    // Only this popup taking the foreground proves focus theft; another window
    // becoming foreground during a smoke run is unrelated desktop activity.
    internal bool HoldsForeground()
    {
        try
        {
            return GetForegroundWindow() == WindowNative.GetWindowHandle(this);
        }
        catch (Exception ex)
        {
            LogService.Error("ui", "Status popup foreground probe failed", ex);
            return true;
        }
    }

    private void ConfigureWindow()
    {
        if (_closed) return;
        if (DesktopPopupWindowFrame.TryConfigure(
                this, WindowWidth, _stackIndex, _visualPreview,
                "STATUS_POPUP", "ui",
                "Status popup positioning failed; later activation may retry", _chrome) is { } size)
        {
            PopupWidth = size.Width;
            PopupHeight = size.Height;
        }
    }
}
