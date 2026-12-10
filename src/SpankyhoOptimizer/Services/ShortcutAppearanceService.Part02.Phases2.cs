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

    private static byte[] BuildTransparentIconPhase()
    {
        // Shell overlays are requested at multiple sizes depending on DPI/view mode.
        // A single 32x32 frame can be cached by Explorer as an opaque black tile on some
        // Windows 11 builds. Ship a real multi-frame transparent ICO instead.
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        byte[][] frames = sizes.Select(BuildTransparentDibFrame).ToArray();

        const int iconHeaderBytes = 6;
        const int directoryEntryBytes = 16;
        int imageOffset = iconHeaderBytes + directoryEntryBytes * sizes.Length;
        int totalBytes = imageOffset + frames.Sum(x => x.Length);

        using var stream = new MemoryStream(totalBytes);
        using var writer = new BinaryWriter(stream);

        writer.Write((ushort)0); // reserved
        writer.Write((ushort)1); // icon
        writer.Write((ushort)sizes.Length);

        int offset = imageOffset;
        for (int i = 0; i < sizes.Length; i++)
        {
            int size = sizes[i];
            writer.Write((byte)(size == 256 ? 0 : size));
            writer.Write((byte)(size == 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[i].Length);
            writer.Write(offset);
            offset += frames[i].Length;
        }

        foreach (byte[] frame in frames) writer.Write(frame);
        writer.Flush();
        return stream.ToArray();
    }
}

