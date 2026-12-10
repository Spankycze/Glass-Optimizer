using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    internal static string RunHoverGlassOpacitySmokePhase(int cycles, System.Diagnostics.Process process, uint before)
    {
        for (int i = 0; i < cycles; i++)
        {
            IntPtr window = CreateWindowExW(
                WsExToolWindow | WsExNoActivate | WsExLayered,
                "STATIC", "Hidden tray glass verification", WsPopup,
                0, 0, 2, 2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(
                    Marshal.GetLastWin32Error(), "Unable to create hidden layered HWND.");
            try
            {
                if (!ApplyVerifiedHoverAlpha(window, TrayGlassOpacity, out Exception? alphaError))
                    throw new InvalidOperationException(
                        "Tray glass alpha is not confirmed by the native compositor.", alphaError);
                // Check an immediate second update: layered attributes must
                // remain set, with no window recreation or visual flashing.
                if (!ApplyVerifiedHoverAlpha(window, TrayGlassOpacity, out alphaError))
                    throw new InvalidOperationException(
                        "Tray glass alpha was lost on repeated native update.", alphaError);
            }
            finally { _ = DestroyWindow(window); }
        }
        uint after = GetGuiResources(process.Handle, 1);
        if (after > before + 4u)
            throw new InvalidOperationException(
                $"Hidden tray glass HWND leak: USER handles {before} -> {after}.");
        return $"FAN_TRAY_GLASS_SMOKE_OK cycles={cycles} alpha={TrayGlassOpacity} " +
            $"userHandlesBefore={before} userHandlesAfter={after}";
    }
}
