using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeTitleBarService
{
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const uint DwmColorNone = 0xFFFFFFFE;

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool DeleteObject(IntPtr value);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool PtInRegion(IntPtr region, int x, int y);

    private const uint GlassResizeSubclassId = 0x53474C41;
    private delegate IntPtr WindowSubclassProc(IntPtr hwnd,uint message,UIntPtr wParam,IntPtr lParam,UIntPtr id,UIntPtr data);
    private static readonly WindowSubclassProc GlassResizeCallback = GlassResizeWindowProc;
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool SetWindowSubclass(IntPtr hwnd,WindowSubclassProc callback,UIntPtr id,UIntPtr data);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd,WindowSubclassProc callback,UIntPtr id);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd,uint message,UIntPtr wParam,IntPtr lParam);
    private static IntPtr GlassResizeWindowProc(IntPtr hwnd,uint message,UIntPtr wParam,IntPtr lParam,UIntPtr id,UIntPtr data)
    {
        if(message == 0x82) RemoveWindowSubclass(hwnd,GlassResizeCallback,id); // WM_NCDESTROY
        IntPtr original=DefSubclassProc(hwnd,message,wParam,lParam);
        if(message != 0x84 || (original.ToInt64() != 1 && original.ToInt64() != 2)) return original;
        try
        {
            if(!GetClientRect(hwnd,out var client)) return original;
            var origin=new NativePoint();
            if(!ClientToScreen(hwnd,ref origin)) return original;
            long packed=lParam.ToInt64();
            int x=(short)(packed & 0xffff)-origin.X,y=(short)((packed >> 16) & 0xffff)-origin.Y;
            if(x < 0 || y < 0 || x >= client.Right || y >= client.Bottom) return original;
            int grip=(int)data.ToUInt32();
            bool left=x<grip,right=x>=client.Right-grip,top=y<grip,bottom=y>=client.Bottom-grip;
            int hit=top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 0;
            return hit == 0 ? original : new IntPtr(hit);
        }
        catch { return original; }
    }
    public static bool TrySetRoundedGlassRegion(IntPtr hwnd, bool rounded, double radius, out int error, bool resizeEdges = true)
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

    public static bool VerifyRoundedGlassRegion(IntPtr hwnd, out string detail)
    {
        detail = "geometry unavailable";
        if (RustNativeCore.TryTitleBarProbeRoundedRegion(hwnd, out bool queried, out var probe))
        {
            if (!queried) return false;
            bool corner = probe.CornerIn != 0, center = probe.CenterIn != 0;
            detail = $"kind={probe.Kind} origin={probe.OriginX},{probe.OriginY} client={probe.ClientWidth}x{probe.ClientHeight} window={probe.WindowWidth}x{probe.WindowHeight} corner={corner} center={center}";
            return probe.Valid != 0;
        }
        if (!GetWindowRect(hwnd, out var window) || !GetClientRect(hwnd, out var client)) return false;
        var origin = new NativePoint();
        if (!ClientToScreen(hwnd, ref origin)) return false;
        IntPtr region = CreateRoundRectRgn(0,0,1,1,1,1);
        if (region == IntPtr.Zero) return false;
        try
        {
            int left = origin.X-window.Left, top = origin.Y-window.Top;
            int kind = GetWindowRgn(hwnd,region);
            bool corner = PtInRegion(region,left,top), center = PtInRegion(region,left+client.Right/2,top+client.Bottom/2);
            detail = $"kind={kind} origin={left},{top} client={client.Right}x{client.Bottom} window={window.Right-window.Left}x{window.Bottom-window.Top} corner={corner} center={center}";
            return kind > 0 && !corner && center;
        }
        finally { DeleteObject(region); }
    }
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    public static bool HasCustomWindowRegion(IntPtr hwnd)
    {
        if (RustNativeCore.TryTitleBarHasCustomRegion(hwnd, out int status))
        {
            if (status == -2) throw new InvalidOperationException("Region query allocation failed");
            return status == 1;
        }
        IntPtr region=CreateRoundRectRgn(0,0,1,1,1,1);
        if(region == IntPtr.Zero) throw new InvalidOperationException("Region query allocation failed");
        try { return GetWindowRgn(hwnd,region) > 0; }
        finally { DeleteObject(region); }
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct FrameMargins { public int Left, Right, Top, Bottom; }
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref FrameMargins margins);


    private const int GclpHbrBackground = -10;
    private static IntPtr _darkBrush;
    private static IntPtr _lightBrush;

}
