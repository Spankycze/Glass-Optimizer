using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{
    private NotifyIconData CreateData(string tip, FanTrayState state)
    {
        IntPtr icon = state switch
        {
            FanTrayState.Warning when _warningIcon != IntPtr.Zero => _warningIcon,
            FanTrayState.Error when _errorIcon != IntPtr.Zero => _errorIcon,
            _ => _appIcon
        };

        return new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _window,
            uID = _id,
            // NOTIFYICON_VERSION_4 without NIF_SHOWTIP asks Explorer to send
            // NIN_POPUPOPEN/CLOSE so our own styled hover card replaces the
            // default single-line shell tooltip.
            uFlags = NifMessage | NifTip | (icon != IntPtr.Zero ? NifIcon : 0),
            uCallbackMessage = WmAppTray,
            hIcon = icon,
            // Defensive 127-character guard also covers TaskbarCreated recovery,
            // not only the ordinary Update() publication path.
            szTip = ClipShellTooltip(tip),
            szInfo = string.Empty,
            szInfoTitle = string.Empty
        };
    }

    private void TryPromoteSelfIcon()
    {
        try
        {
            using RegistryKey? root = Registry.CurrentUser.OpenSubKey(
                @"Control Panel\NotifyIconSettings", writable: true);
            if (root == null) return;

            string exe = Environment.ProcessPath ?? string.Empty;
            var stale = new List<string>();

            foreach (string subName in root.GetSubKeyNames())
            {
                using RegistryKey? key = root.OpenSubKey(subName, writable: true);
                if (key == null) continue;

                string path = key.GetValue("ExecutablePath")?.ToString() ?? string.Empty;
                string tooltip = key.GetValue("InitialTooltip")?.ToString() ?? string.Empty;
                bool ours = path.Contains("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase) ||
                            tooltip.Contains("Spankyho Fan", StringComparison.OrdinalIgnoreCase);

                if (!ours) continue;

                if (!string.IsNullOrWhiteSpace(exe) &&
                    path.Equals(exe, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                }
                else if (!string.IsNullOrWhiteSpace(path) &&
                         path.Contains("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase))
                {
                    stale.Add(subName);
                }
            }

            foreach (string subName in stale)
            {
                try { root.DeleteSubKeyTree(subName, throwOnMissingSubKey: false); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Tray icon promotion failed", ex);
        }
    }

    public void Dispose()
    {
        // The HWND/HICON set has already been released (or its owner has
        // started releasing it). Never post shutdown to a stale HWND.
        if (Volatile.Read(ref _disposeCoreStarted) != 0) return;
        if (_ownerMessageThread is { } thread &&
            Environment.CurrentManagedThreadId != _ownerManagedThreadId)
        {
            if (_window != IntPtr.Zero)
                _ = PostMessageW(_window, WmTrayShutdown, UIntPtr.Zero, IntPtr.Zero);
            _ = thread.Join(TimeSpan.FromSeconds(3));
            return;
        }
        DisposeCore();
    }


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hWnd;
        public uint message;
        public UIntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public Point pt;
        public uint lPrivate;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WindowProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);


}
