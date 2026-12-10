using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeTitleBarService
{

    public static bool TrySetRoundedGlassRegionPhase(IntPtr hwnd, bool rounded, double radius, out int error, bool resizeEdges = true)
    {
        error = 0;
        if (hwnd == IntPtr.Zero) { error = -1; return false; }
        if (!rounded)
        {
            RemoveWindowSubclass(hwnd,GlassResizeCallback,new UIntPtr(GlassResizeSubclassId));
            if (RustNativeCore.TryTitleBarSetRoundedRegion(hwnd, false, radius, out bool cleared, out error))
                return cleared;
            if (SetWindowRgn(hwnd, IntPtr.Zero, true) != 0) return true;
            error = Marshal.GetLastWin32Error(); return false;
        }
        if (RustNativeCore.TryTitleBarSetRoundedRegion(hwnd, true, radius, out bool applied, out error))
        {
            if (!applied) return false;
            if (!resizeEdges)
            {
                RemoveWindowSubclass(hwnd, GlassResizeCallback, new UIntPtr(GlassResizeSubclassId));
                return true;
            }
            // Windows owns the HRGN. The client edge must remain a native resize target.
            int rustGrip = Math.Max(1, (int)Math.Round(radius * 8 / 25));
            if (SetWindowSubclass(hwnd, GlassResizeCallback, new UIntPtr(GlassResizeSubclassId), new UIntPtr((uint)rustGrip))) return true;
            error = -3; return false;
        }
        if (!GetWindowRect(hwnd, out var window) || !GetClientRect(hwnd, out var client))
        { error = Marshal.GetLastWin32Error(); return false; }
        var origin = new NativePoint();
        if (!ClientToScreen(hwnd, ref origin)) { error = Marshal.GetLastWin32Error(); return false; }
        int left = origin.X-window.Left, top = origin.Y-window.Top;
        int diameter = Math.Max(2, (int)Math.Round(radius*2));
        IntPtr region = CreateRoundRectRgn(left,top,left+client.Right+1,top+client.Bottom+1,diameter,diameter);
        if (region == IntPtr.Zero) { error = -2; return false; }
        if (SetWindowRgn(hwnd, region, true) != 0)
        {
            if (!resizeEdges)
            {
                RemoveWindowSubclass(hwnd, GlassResizeCallback, new UIntPtr(GlassResizeSubclassId));
                return true;
            }
            // Windows owns the HRGN. The client edge must remain a native resize target.
            int grip = Math.Max(1,(int)Math.Round(radius*8/25));
            if (SetWindowSubclass(hwnd,GlassResizeCallback,new UIntPtr(GlassResizeSubclassId),new UIntPtr((uint)grip))) return true;
            error = -3; return false;
        }
        error = Marshal.GetLastWin32Error();
        DeleteObject(region);
        return false;
    }
}

