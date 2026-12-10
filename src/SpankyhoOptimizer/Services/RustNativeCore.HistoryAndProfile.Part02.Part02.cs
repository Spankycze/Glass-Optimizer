using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryValidateRawProfileUtf8(
        ReadOnlySpan<byte> rawBytes,
        out int statusCode,
        out int bomOffset)
    {
        statusCode = -1;
        bomOffset = 0;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            byte dummy = 0;
            ref byte dataRef = ref (rawBytes.IsEmpty
                ? ref dummy
                : ref MemoryMarshal.GetReference(rawBytes));
            int rc = spanky_user_profile_validate_raw_utf8(
                ref dataRef,
                (nuint)rawBytes.Length,
                out nuint bom);
            if (rc < 0) return false;
            statusCode = rc;
            bomOffset = (int)bom;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryValidateUserProfileKey(string? key, out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_user_profile_validate_key_utf16(key);
            if (rc < 0) return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryUserProfileKeeps(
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

    internal static bool TryCanonicalizeUserProfileKeys(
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

    internal static bool TryClassifyProfileReadFailure(
        int failureKind,
        out bool useDefaults,
        out bool isUntrusted,
        out bool stableInvalid)
    {
        useDefaults = false;
        isUntrusted = true;
        stableInvalid = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            if (spanky_user_profile_classify_read_failure(
                failureKind,
                out byte u,
                out byte t,
                out byte s) != 1)
                return false;
            useDefaults = u != 0;
            isUntrusted = t != 0;
            stableInvalid = s != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
