using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private static IconAlphaProbe ProbeIconAlphaPhase(string path, IntPtr icon, IntPtr dc, IntPtr color, IntPtr mask)
    {
        try
        {
            if (!GetIconInfo(icon, out GdiIconInfo iconInfo))
                throw new InvalidOperationException($"GetIconInfo failed for '{Path.GetFileName(path)}' win32Error={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}.");
            color = iconInfo.hbmColor;
            mask = iconInfo.hbmMask;
            if (color == IntPtr.Zero)
                throw new InvalidOperationException($"Windows decoded '{Path.GetFileName(path)}' without a colour bitmap.");
            if (GetObjectW(color, System.Runtime.InteropServices.Marshal.SizeOf<GdiBitmap>(), out GdiBitmap bmp) == 0)
                throw new InvalidOperationException($"GetObjectW failed for '{Path.GetFileName(path)}' win32Error={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}.");

            int width = bmp.bmWidth;
            int height = bmp.bmHeight;
            int byteCount = checked(width * height * 4);
            var header = new ProbeBitmapInfoHeader
            {
                Size = 40,
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = 0,
                SizeImage = (uint)byteCount,
            };
            byte[] pixels = new byte[byteCount];
            if (GetDIBits(dc, color, 0, (uint)height, pixels, ref header, 0) != height)
                throw new InvalidOperationException($"GetDIBits could not read pixels of '{Path.GetFileName(path)}'.");

            int nonTransparentPixels = 0;
            int maximumAlpha = 0;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                int alpha = pixels[i];
                if (alpha != 0) nonTransparentPixels++;
                if (alpha > maximumAlpha) maximumAlpha = alpha;
            }
            return new IconAlphaProbe(width, height, bmp.bmBitsPixel, nonTransparentPixels, maximumAlpha);
        }
        finally
        {
            if (mask != IntPtr.Zero) DeleteObject(mask);
            if (color != IntPtr.Zero) DeleteObject(color);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            DestroyIcon(icon);
        }
    }
}
