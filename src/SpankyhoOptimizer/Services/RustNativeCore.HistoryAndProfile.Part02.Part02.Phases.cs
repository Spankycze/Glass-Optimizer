using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryCanonicalizeUserProfileKeysPhase(
        string[] input,
        out string[] canonical,
        out bool hasInvalidKey)
    {
        canonical = Array.Empty<string>();
        hasInvalidKey = false;
        if (input is null || !IsAvailable || Version < HistoryAndProfileAbi) return false;
        if (input.Length == 0) return true;
        try
        {
            int count = input.Length;
            int totalChars = 0;
            for (int i = 0; i < count; i++)
            {
                string? item = input[i];
                if (item is null)
                {
                    hasInvalidKey = true;
                    return true;
                }
                totalChars += item.Length;
            }

            Span<ushort> buf = totalChars <= 512 ? stackalloc ushort[Math.Max(1, totalChars)] : new ushort[totalChars];
            Span<int> offsets = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> lengths = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> outIndices = count <= 64 ? stackalloc int[count] : new int[count];

            int cursor = 0;
            for (int i = 0; i < count; i++)
            {
                string item = input[i];
                offsets[i] = cursor;
                lengths[i] = item.Length;
                if (item.Length > 0)
                {
                    MemoryMarshal.Cast<char, ushort>(item.AsSpan()).CopyTo(buf.Slice(cursor, item.Length));
                    cursor += item.Length;
                }
            }

            nint rc = spanky_user_profile_canonicalize_keys(
                ref MemoryMarshal.GetReference(buf),
                (nuint)totalChars,
                ref MemoryMarshal.GetReference(offsets),
                ref MemoryMarshal.GetReference(lengths),
                (nuint)count,
                ref MemoryMarshal.GetReference(outIndices),
                (nuint)outIndices.Length);

            if (rc == ProfileCanonInvalidKey)
            {
                hasInvalidKey = true;
                return true;
            }
            if (rc < 0 || rc > count)
                return false;

            int kept = (int)rc;
            var result = new string[kept];
            for (int i = 0; i < kept; i++)
                result[i] = input[outIndices[i]];
            canonical = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

