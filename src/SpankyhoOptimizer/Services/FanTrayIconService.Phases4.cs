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

    private (int OwnerManagedThreadId, IntPtr Window, int TrayIconSize, bool AppIconOwned, IntPtr AppIcon) FanTrayCtorIconsPhase()
    {
        int ownerManagedThreadId = Environment.CurrentManagedThreadId;
        IntPtr window = CreateWindowExW(
            0,
            "STATIC",
            "Spankyho Fan Agent",
            0,
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (window == IntPtr.Zero)
            throw new InvalidOperationException("Nelze vytvořit skryté okno pro tray ikonu.");

        // Respect taskbar DPI: loading a fixed 16px raster and letting Explorer
        // upscale it makes the high-contrast mark blurry on 125–200% displays.
        int trayIconSize = GetTrayIconSize();
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico");
        if (!File.Exists(iconPath))
            iconPath = Path.Combine(AppContext.BaseDirectory, "App.ico");

        IntPtr appBrand = File.Exists(iconPath)
            ? LoadImageW(IntPtr.Zero, iconPath, ImageIcon, _trayIconSize, _trayIconSize, LrLoadFromFile)
            : IntPtr.Zero;
        bool appIconOwned = appBrand != IntPtr.Zero;
        IntPtr appIcon = appIconOwned ? appBrand : LoadIconW(IntPtr.Zero, (IntPtr)32512);
        return (ownerManagedThreadId, window, trayIconSize, appIconOwned, appIcon);
    }
}

