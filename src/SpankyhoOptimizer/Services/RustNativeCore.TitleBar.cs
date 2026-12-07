using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint TitleBarAbi = 0x000D8800;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RoundedRegionProbe
    {
        public int Kind;
        public int OriginX;
        public int OriginY;
        public int ClientWidth;
        public int ClientHeight;
        public int WindowWidth;
        public int WindowHeight;
        public byte CornerIn;
        public byte CenterIn;
        public byte Valid;
        public byte Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ResizeEdgeProbe
    {
        public int Status;
        public int FailedX;
        public int FailedY;
        public int Actual;
        public int Expected;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CaptionPixelProbe
    {
        public int Status;
        public int Width;
        public int FlushHr;
        public uint Expected;
        public uint P1;
        public uint P2;
        public uint P3;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_set_dwm_u32_attribute(nint hwnd, uint attribute, uint value, out int hr);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_round_corners(nint hwnd, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_apply_glass_border(nint hwnd, byte dark, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_apply_colors(nint hwnd, byte dark, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_remove_popup_frame(nint hwnd, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_set_rounded_region(nint hwnd, byte rounded, double radius, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_probe_rounded_region(nint hwnd, out RoundedRegionProbe probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_has_custom_region(nint hwnd);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_verify_resize_edges(nint hwnd, out ResizeEdgeProbe probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_verify_caption_pixels(nint hwnd, byte dark, out CaptionPixelProbe probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_titlebar_apply_class_background(nint hwnd, byte dark, out uint color);

    internal static bool TryTitleBarSetDwmU32Attribute(nint hwnd, uint attribute, uint value, out bool succeeded, out int hr)
    {
        succeeded = false;
        hr = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_set_dwm_u32_attribute(hwnd, attribute, value, out hr);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarRoundCorners(nint hwnd, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_round_corners(hwnd, out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarApplyGlassBorder(nint hwnd, bool dark, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_apply_glass_border(hwnd, (byte)(dark ? 1 : 0), out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarApplyColors(nint hwnd, bool dark, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_apply_colors(hwnd, (byte)(dark ? 1 : 0), out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarRemovePopupFrame(nint hwnd, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_remove_popup_frame(hwnd, out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarSetRoundedRegion(nint hwnd, bool rounded, double radius, out bool succeeded, out int error)
    {
        succeeded = false;
        error = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_set_rounded_region(hwnd, (byte)(rounded ? 1 : 0), radius, out error);
            if (rc < 0) return false;
            succeeded = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarProbeRoundedRegion(nint hwnd, out bool queried, out RoundedRegionProbe probe)
    {
        queried = false;
        probe = default;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_probe_rounded_region(hwnd, out probe);
            if (rc < 0) return false;
            queried = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarHasCustomRegion(nint hwnd, out int status)
    {
        status = -1;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_has_custom_region(hwnd);
            if (rc == -1) return false;
            status = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarVerifyResizeEdges(nint hwnd, out ResizeEdgeProbe probe)
    {
        probe = default;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            return spanky_titlebar_verify_resize_edges(hwnd, out probe) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarVerifyCaptionPixels(nint hwnd, bool dark, out CaptionPixelProbe probe)
    {
        probe = default;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            return spanky_titlebar_verify_caption_pixels(hwnd, (byte)(dark ? 1 : 0), out probe) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryTitleBarApplyClassBackground(nint hwnd, bool dark, out int outcome, out uint color)
    {
        outcome = -1;
        color = 0;
        if (hwnd == 0 || !IsAvailable || Version < TitleBarAbi) return false;
        try
        {
            int rc = spanky_titlebar_apply_class_background(hwnd, (byte)(dark ? 1 : 0), out color);
            if (rc == -1) return false;
            outcome = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
