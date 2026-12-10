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
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            throw new InvalidOperationException("Unable to obtain read-only screen DC for tray GDI smoke.");

        const int rounds = 96;
        // Test-only diagnostic: explicit CLI opt-in, never from the FanAgent.
        if (!string.IsNullOrWhiteSpace(captureDir))
            Directory.CreateDirectory(captureDir);
        IntPtr[] headers = new IntPtr[3], bodies = new IntPtr[3];
        try
        {
            for (int dpiIndex = 0; dpiIndex < 3; dpiIndex++)
            {
                // 100%, 200% and 300% physical popup sizes.
                int scale = dpiIndex + 1;
                headers[dpiIndex] = CreateFontW(-17 * scale, 0, 0, 0, 700, 0, 0, 0,
                    1, 0, 0, 5, 0, "Segoe UI");
                bodies[dpiIndex] = CreateFontW(-13 * scale, 0, 0, 0, 400, 0, 0, 0,
                    1, 0, 0, 5, 0, "Segoe UI");
                if (headers[dpiIndex] == IntPtr.Zero || bodies[dpiIndex] == IntPtr.Zero)
                    throw new InvalidOperationException("Tray test DPI font initialization failed.");
            }
            for (int i = 0; i < rounds; i++)
            {
                int dpiIndex = i % 3;
                int statusIndex = (i / 3) % 3;
                int scale = dpiIndex + 1;
                int width = 480 * scale, height = 220 * scale;
                IntPtr sourceDc = IntPtr.Zero, destinationDc = IntPtr.Zero;
                IntPtr sourceBitmap = IntPtr.Zero, destinationBitmap = IntPtr.Zero;
                IntPtr sourceOriginal = IntPtr.Zero, destinationOriginal = IntPtr.Zero;
                try
                {
                    sourceDc = CreateCompatibleDC(screenDc);
                    destinationDc = CreateCompatibleDC(screenDc);
                    sourceBitmap = CreateCompatibleBitmap(screenDc, width, height);
                    destinationBitmap = CreateCompatibleBitmap(screenDc, width, height);
                    if (sourceDc == IntPtr.Zero || destinationDc == IntPtr.Zero ||
                        sourceBitmap == IntPtr.Zero || destinationBitmap == IntPtr.Zero)
                        throw new InvalidOperationException("Tray offscreen GDI allocation failed.");
                    sourceOriginal = SelectObject(sourceDc, sourceBitmap);
                    destinationOriginal = SelectObject(destinationDc, destinationBitmap);
                    if (sourceOriginal == IntPtr.Zero || destinationOriginal == IntPtr.Zero ||
                        sourceOriginal == new IntPtr(-1) || destinationOriginal == new IntPtr(-1))
                        throw new InvalidOperationException("Tray offscreen GDI bitmap selection failed.");

                    // This is the actual production renderer, not a simplified
                    // duplicate of its rounded panels or RPM cells.
                    string tooltip = statusIndex switch
                    {
                        0 => "CPU 51°C • Fan 1200/1300/1400/1500 RPM • AUTO65 • AI AUTO",
                        1 => "CPU 91°C • Fan 1620/1740/1860/1980 RPM • AUTO65 • DIABLO PERF • AI 77",
                        _ => "CPU —°C • RPM — • Balanced"
                    };
                    PaintHoverCard(sourceDc, width, height, tooltip,
                        (FanTrayState)statusIndex, headers[dpiIndex], bodies[dpiIndex]);
                      uint secondaryPanel = Rgb(32, 32, 32);
                      uint outerCard = Rgb(32, 32, 32);
                     if (!BitBlt(destinationDc, 0, 0, width, height, sourceDc, 0, 0, SrcCopy))
                         throw new InvalidOperationException("Tray rendered card GDI bitmap copy failed.");
                     uint pBackgroundTop = GetPixel(destinationDc, 5 * scale, 5 * scale);
                     uint pBackgroundLeft = GetPixel(destinationDc, 2 * scale, 140 * scale);
                      uint pFan = GetPixel(destinationDc, 440 * scale, 180 * scale);
                     uint pOuter = GetPixel(destinationDc, 290 * scale, 180 * scale);
                     uint pBackgroundBottom = GetPixel(destinationDc, 400 * scale, height - 10 * scale);
                     uint pCpu = GetPixel(destinationDc, 32 * scale, 58 * scale);
                     uint pBackgroundBottomLeft = GetPixel(destinationDc, 32 * scale, height - 10 * scale);
                      if (pBackgroundTop != Rgb(24, 24, 24) ||
                         pBackgroundLeft != Rgb(24, 24, 24) ||
                          pFan != secondaryPanel || pOuter != outerCard ||
                          pBackgroundBottom != Rgb(24, 24, 24) ||
                          pCpu != Rgb(32, 32, 32) ||
                           pBackgroundBottomLeft != Rgb(24, 24, 24))
                          throw new InvalidOperationException($"Tray rendered card GDI pixel smoke failed at frame {i}.");
                    if (!string.IsNullOrWhiteSpace(captureDir) && i < 9)
                    {
                        // Deselect before GetDIBits (Win32 requirement).
                        _ = SelectObject(destinationDc, destinationOriginal);
                        destinationOriginal = IntPtr.Zero;
                        string bmp = Path.Combine(captureDir,
                            $"tray-status-{statusIndex}-dpi-{scale}x.bmp");
                        SaveTrayDiagnosticBmp(screenDc, destinationBitmap,
                            width, height, bmp);
                    }
                }
                finally
                {
                    if (sourceDc != IntPtr.Zero &&
                        sourceOriginal != IntPtr.Zero && sourceOriginal != new IntPtr(-1))
                        _ = SelectObject(sourceDc, sourceOriginal);
                    if (destinationDc != IntPtr.Zero &&
                        destinationOriginal != IntPtr.Zero && destinationOriginal != new IntPtr(-1))
                        _ = SelectObject(destinationDc, destinationOriginal);
                    if (sourceBitmap != IntPtr.Zero) _ = DeleteObject(sourceBitmap);
                    if (destinationBitmap != IntPtr.Zero) _ = DeleteObject(destinationBitmap);
                    if (sourceDc != IntPtr.Zero) _ = DeleteDC(sourceDc);
                    if (destinationDc != IntPtr.Zero) _ = DeleteDC(destinationDc);
                }
            }
        }
        finally
        {
            for (int i = 0; i < 3; i++)
            {
                if (headers[i] != IntPtr.Zero) _ = DeleteObject(headers[i]);
                if (bodies[i] != IntPtr.Zero) _ = DeleteObject(bodies[i]);
            }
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
