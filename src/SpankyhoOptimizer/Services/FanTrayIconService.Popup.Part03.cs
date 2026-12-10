using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    // Invoked only from the isolated release-service smoke; never from the
    // long-running FanAgent. Exercises the same native GDI allocators, rounded
    // painter and buffer transfer without creating a tray icon or touching
    // the user's desktop pixels.
    internal static string RunHoverGdiResourceSmoke(string? captureDir = null,
        bool steadyState = false)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint before = GetGuiResources(process.Handle, 0);
        var (screenDc, rounds, headers, bodies) = RunHoverGdiSetupPhase(captureDir);
        try
        {
            RunHoverGdiRoundsPhase(screenDc, captureDir, rounds, headers, bodies);
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, screenDc);
        }
        uint after = GetGuiResources(process.Handle, 0);
        uint growthBudget = steadyState ? 1u : 8u;
        if (after > before + growthBudget)
            throw new InvalidOperationException(
                $"Tray GDI resources grew after {rounds} draws: {before} -> {after}; " +
                $"steadyState={steadyState} budget={growthBudget}.");
        return $"FAN_TRAY_GDI_SMOKE_OK draws={rounds} dpiScales=1x,2x,3x " +
            $"gdiBefore={before} gdiAfter={after} steadyState={steadyState}";
    }

    private void EnsureHoverFonts(int width)
    {
        if (_popupFontWidth == width &&
            _popupHeaderFont != IntPtr.Zero && _popupBodyFont != IntPtr.Zero) return;
        // A tray popup can move to a differently scaled monitor during one session.
        // Recreate cached GDI fonts when the physical popup width changes.
        if (_popupHeaderFont != IntPtr.Zero) _ = DeleteObject(_popupHeaderFont);
        if (_popupBodyFont != IntPtr.Zero) _ = DeleteObject(_popupBodyFont);
        double scale = width / 480d;
        _popupHeaderFont = CreateFontW(-(int)Math.Round(19 * scale), 0, 0, 0, 700,
            0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _popupBodyFont = CreateFontW(-(int)Math.Round(15 * scale), 0, 0, 0, 400,
            0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        _popupFontWidth = width;
    }

    internal static uint HoverStatusAccent(FanTrayState state) => state switch
    {
        FanTrayState.Error => Rgb(251, 130, 133),
        FanTrayState.Warning => Rgb(248, 192, 96),
        _ => Rgb(94, 181, 255)
    };


    [StructLayout(LayoutKind.Sequential)]
    private struct TrayRect { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrayNotifyIconIdentifier
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrayMonitorInfo
    {
        public uint cbSize;
        public TrayRect rcMonitor, rcWork;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrayPaintStruct
    {
        public IntPtr hdc;
        public int fErase;
        public TrayRect rcPaint;
        public int fRestore, fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }


}
