using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryUserProfileKeepsPhase(
        bool isUntrusted,
        string[]? keepFeatures,
        string? key,
        out bool keeps)
    {
        keeps = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        if (isUntrusted || keepFeatures is null || keepFeatures.Length == 0 || key is null)
        {
            keeps = false;
            return true;
        }
        try
        {
            int count = keepFeatures.Length;
            int totalChars = 0;
            for (int i = 0; i < count; i++)
            {
                string? item = keepFeatures[i];
                if (item is null) return false;
                totalChars += item.Length;
            }

            Span<ushort> buf = totalChars <= 512 ? stackalloc ushort[Math.Max(1, totalChars)] : new ushort[totalChars];
            Span<int> offsets = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> lengths = count <= 64 ? stackalloc int[count] : new int[count];

            int cursor = 0;
            for (int i = 0; i < count; i++)
            {
                string item = keepFeatures[i];
                offsets[i] = cursor;
                lengths[i] = item.Length;
                if (item.Length > 0)
                {
                    MemoryMarshal.Cast<char, ushort>(item.AsSpan()).CopyTo(buf.Slice(cursor, item.Length));
                    cursor += item.Length;
                }
            }

            ushort emptyKey = 0;
            ReadOnlySpan<ushort> keySpan = MemoryMarshal.Cast<char, ushort>(key.AsSpan());
            ref ushort keyRef = ref (keySpan.IsEmpty ? ref emptyKey : ref MemoryMarshal.GetReference(keySpan));

            int rc = spanky_user_profile_keeps_key(
                0,
                ref MemoryMarshal.GetReference(buf),
                (nuint)totalChars,
                ref MemoryMarshal.GetReference(offsets),
                ref MemoryMarshal.GetReference(lengths),
                (nuint)count,
                ref keyRef,
                (nuint)keySpan.Length);
            if (rc < 0) return false;
            keeps = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

