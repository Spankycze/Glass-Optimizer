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
        return TryUserProfileKeepsPhase(isUntrusted, keepFeatures, key, out keeps);
    }

    internal static bool TryCanonicalizeUserProfileKeys(
        string[] input,
        out string[] canonical,
        out bool hasInvalidKey)
    {
        return TryCanonicalizeUserProfileKeysPhase(input, out canonical, out hasInvalidKey);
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
