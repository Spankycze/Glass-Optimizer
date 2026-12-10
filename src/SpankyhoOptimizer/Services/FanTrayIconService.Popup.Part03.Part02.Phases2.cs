using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private void DrawHoverPopupPhase(IntPtr hwnd, TrayPaintStruct paint, IntPtr paintDc, IntPtr bufferDc, IntPtr bufferBitmap, IntPtr oldBitmap, IntPtr dc)
    {
        try
        {
            _ = GetClientRect(hwnd, out TrayRect bounds);
            int width = Math.Max(1, bounds.right - bounds.left);
            int height = Math.Max(1, bounds.bottom - bounds.top);
            // Paint complete card offscreen, then transfer once. This avoids
            // flashing between separate GDI background/text/rounded-cell draws.
            bufferDc = CreateCompatibleDC(paintDc);
            if (bufferDc != IntPtr.Zero)
            {
                bufferBitmap = CreateCompatibleBitmap(paintDc, width, height);
                if (bufferBitmap != IntPtr.Zero)
                {
                    oldBitmap = SelectObject(bufferDc, bufferBitmap);
                    if (oldBitmap != IntPtr.Zero && oldBitmap != new IntPtr(-1))
                        dc = bufferDc;
                }
            }
            EnsureHoverFonts(width);
            PaintHoverCard(dc, width, height, Volatile.Read(ref _popupTooltip),
                _state, _popupHeaderFont, _popupBodyFont);
            if (dc == bufferDc)
                _ = BitBlt(paintDc, 0, 0, width, height, bufferDc, 0, 0, SrcCopy);
        }
        finally
        {
            if (dc == bufferDc && oldBitmap != IntPtr.Zero)
                _ = SelectObject(bufferDc, oldBitmap);
            if (bufferBitmap != IntPtr.Zero) _ = DeleteObject(bufferBitmap);
            if (bufferDc != IntPtr.Zero) _ = DeleteDC(bufferDc);
            _ = EndPaint(hwnd, ref paint);
        }
    }
}
