using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShortcutAppearanceService
{

    private static byte[] BuildTransparentDibFramePhase(int size)
    {
        const int bitmapHeaderBytes = 40;
        int xorBytes = checked(size * size * 4);
        int maskStride = ((size + 31) / 32) * 4;
        int maskBytes = checked(maskStride * size);

        using var stream = new MemoryStream(bitmapHeaderBytes + xorBytes + maskBytes);
        using var writer = new BinaryWriter(stream);
        writer.Write(bitmapHeaderBytes);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(xorBytes + maskBytes);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        // Do not emit a mathematically empty all-alpha-zero frame. Some Explorer/icon-cache
        // paths can persist that as a black fallback tile after a later shell restart.
        // Keep one practically invisible alpha=1 white pixel so the frame is a valid non-empty
        // 32-bit image, while the AND mask still keeps every other pixel transparent.
        var xor = new byte[xorBytes];
        xor[0] = 0xFF;
        xor[1] = 0xFF;
        xor[2] = 0xFF;
        xor[3] = 0x01;
        writer.Write(xor);

        var mask = Enumerable.Repeat((byte)0xFF, maskBytes).ToArray();
        if (mask.Length > 0) mask[0] = 0x7F;
        writer.Write(mask);
        writer.Flush();
        return stream.ToArray();
    }
}

