using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    private void QueueHoverRefresh()
    {
        int generation = Volatile.Read(ref _popupRefreshGeneration);
        if (!TryAcquireHoverRefreshSlot(ref _popupRefreshQueued, generation))
            return;
        if (!PostMessageW(_popupWindow, WmPopupRefresh,
                new UIntPtr(unchecked((uint)generation)), IntPtr.Zero))
            _ = TryAcknowledgeHoverRefreshSlot(ref _popupRefreshQueued, generation);
    }

    private static bool ApplyVerifiedHoverAlpha(IntPtr hwnd, byte opacity, out Exception? error)
    {
        error = null;
        if (!SetLayeredWindowAttributes(hwnd, 0, opacity, LwaAlpha))
            error = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                "SetLayeredWindowAttributes failed.");
        else if (!GetLayeredWindowAttributes(hwnd, out _, out byte actual, out uint flags))
            error = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                "GetLayeredWindowAttributes failed.");
        else if (actual != opacity || (flags & LwaAlpha) == 0)
            error = new InvalidOperationException(
                $"Tray opacity read-back mismatch: expected={opacity}, actual={actual}, flags=0x{flags:X}.");
        return error is null;
    }

    // Hidden HWND test: checks the real Windows compositor API rather than
    // just a C# constant. It creates no tray icon and changes no UI settings.
    internal static string RunHoverGlassOpacitySmoke()
    {
        const int cycles = 24;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint before = GetGuiResources(process.Handle, 1);
        return RunHoverGlassOpacitySmokePhase(cycles, process, before);
    }

    private IntPtr PopupWndProcCore(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam)
    {
        // Per-monitor DPI notifications can target the popup itself without
        // reaching the owner tray HWND. Discard its old geometry and epoch;
        // the next shell hover computes a fresh work area and DPI before show.
        // Never use the OS-suggested rect for a hidden, no-activate card.
        if (NeedsHoverReposition(message))
        {
            HideHoverPopup();
            if (message == WmDpiChanged) return IntPtr.Zero;
        }
        if (message == WmPopupRefresh)
        {
            // Only this hover epoch may release its own pending slot. A stale
            // queued message after hide/reopen must never consume a new frame.
            int generation = unchecked((int)(uint)wParam.ToUInt64());
            if (TryAcknowledgeHoverRefreshSlot(ref _popupRefreshQueued, generation) &&
                _popupVisible)
                _ = InvalidateRect(hwnd, IntPtr.Zero, false);
            return IntPtr.Zero;
        }
        return PopupWndProcCorePhase(hwnd, message, wParam, lParam);
    }

    private static uint Rgb(byte r, byte g, byte b) =>
        (uint)(r | (g << 8) | (b << 16));

    private static void Fill(IntPtr dc, int left, int top, int right, int bottom,
        uint color)
    {
        IntPtr brush = CreateSolidBrush(color);
        try
        {
            var rect = new TrayRect { left = left, top = top,
                right = right, bottom = bottom };
            _ = FillRect(dc, ref rect, brush);
        }
        finally { _ = DeleteObject(brush); }
    }

    private static void FillRounded(IntPtr dc, int left, int top, int right, int bottom,
        int corner, uint color)
    {
        IntPtr region = CreateRoundRectRgn(left, top, right, bottom, corner, corner);
        if (region == IntPtr.Zero)
        {
            Fill(dc, left, top, right, bottom, color);
            return;
        }
        try
        {
            IntPtr brush = CreateSolidBrush(color);
            if (brush == IntPtr.Zero) return;
            try { _ = FillRgn(dc, region, brush); }
            finally { _ = DeleteObject(brush); }
        }
        finally { _ = DeleteObject(region); }
    }

    internal static string FormatCpuTrayValue(string? raw)
    {
        string value = raw?.Trim() ?? string.Empty;
        if (value.StartsWith("CPU ", StringComparison.OrdinalIgnoreCase))
            value = value[4..].Trim();
        return string.IsNullOrWhiteSpace(value) || value == "—°C" ? "—" : value;
    }

    internal static string[]? ParseFanRpmValues(string fanText)
    {
        if (!fanText.StartsWith("Fan ", StringComparison.OrdinalIgnoreCase) ||
            !fanText.EndsWith(" RPM", StringComparison.OrdinalIgnoreCase))
            return null;
        string[] values = fanText[4..^4].Split('/',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (values.Length is < 1 or > 4) return null;
        foreach (string value in values)
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int rpm) ||
                rpm <= 100 || rpm > 99999)
                return null;
        }
        return values;
    }

    private static void SaveTrayDiagnosticBmp(IntPtr dc, IntPtr bitmap,
        int width, int height, string path)
    {
        int byteCount = checked(width * height * 4);
        byte[] pixels = new byte[byteCount];
        var info = new TrayBitmapInfoHeader
        {
            Size = 40, Width = width, Height = -height,
            Planes = 1, BitCount = 32, Compression = 0,
            SizeImage = (uint)byteCount
        };
        if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref info, 0) != height)
            throw new InvalidOperationException("Unable to capture tray GDI diagnostic pixels.");
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0x4D42);
        writer.Write(checked((uint)(54 + byteCount)));
        writer.Write((uint)0);
        writer.Write((uint)54);
        writer.Write((uint)40);
        writer.Write(width);
        writer.Write(-height);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write((uint)0);
        writer.Write((uint)byteCount);
        writer.Write(0);
        writer.Write(0);
        writer.Write((uint)0);
        writer.Write((uint)0);
        writer.Write(pixels);
    }
}