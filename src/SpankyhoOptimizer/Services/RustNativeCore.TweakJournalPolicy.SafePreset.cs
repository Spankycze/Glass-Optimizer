using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private static bool TryEncodeNewlineItems(
        IReadOnlyList<string> items,
        out byte[]? utf8,
        out int count)
    {
        utf8 = null;
        count = items.Count;
        if (count == 0)
            return true;

        var sb = new StringBuilder(count * 24);
        for (int i = 0; i < count; i++)
        {
            string? item = items[i];
            if (item is null || item.Contains('\n'))
                return false;
            if (i > 0)
                sb.Append('\n');
            sb.Append(item);
        }
        utf8 = Encoding.UTF8.GetBytes(sb.ToString());
        return true;
    }

    internal static bool TrySafePresetAllows(
        bool isUntrusted,
        string[]? excludedTweakIds,
        string? tweakId,
        out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi || tweakId is null)
            return false;
        if (isUntrusted || excludedTweakIds is null)
        {
            try
            {
                int quick = spanky_safe_preset_allows_utf8(
                    (byte)(isUntrusted ? 1 : 0),
                    (byte)(excludedTweakIds is not null ? 1 : 0),
                    null,
                    0,
                    0,
                    null,
                    0);
                if (quick is not (0 or 1))
                    return false;
                allowed = quick == 1;
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { _available = false; return false; }
            catch (BadImageFormatException) { _available = false; return false; }
        }

        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        byte[] idBytes = Encoding.UTF8.GetBytes(tweakId);
        try
        {
            int result = spanky_safe_preset_allows_utf8(
                0,
                1,
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount,
                idBytes,
                (nuint)idBytes.Length);
            if (result is not (0 or 1))
                return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySafePresetValidateExclusions(
        string[] excludedTweakIds,
        out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        try
        {
            int result = spanky_safe_preset_validate_exclusions_utf8(
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount);
            if (result is not (PresetValidateOk or PresetValidateInvalidExclusion))
                return false;
            valid = result == PresetValidateOk;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySafePresetNormalizeExclusions(
        IReadOnlyList<string> excludedTweakIds,
        out string[] normalized)
    {
        normalized = Array.Empty<string>();
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        if (!TryEncodeNewlineItems(excludedTweakIds, out byte[]? exclBytes, out int itemCount))
            return false;
        if (itemCount == 0)
            return true;

        try
        {
            int initialCap = Math.Max(exclBytes?.Length ?? 0, 64);
            byte[] buffer = new byte[initialCap];
            int status = spanky_safe_preset_normalize_exclusions_utf8(
                exclBytes,
                (nuint)(exclBytes?.Length ?? 0),
                itemCount,
                buffer,
                (nuint)buffer.Length,
                out nuint outLen);

            if (status == PresetNormalizeBufferTooSmall)
            {
                if (outLen > int.MaxValue)
                    return false;
                buffer = new byte[(int)outLen];
                status = spanky_safe_preset_normalize_exclusions_utf8(
                    exclBytes,
                    (nuint)(exclBytes?.Length ?? 0),
                    itemCount,
                    buffer,
                    outLen,
                    out outLen);
            }

            if (status != PresetNormalizeOk)
                return false;

            if (outLen == 0)
            {
                normalized = Array.Empty<string>();
                return true;
            }
            string joined = Encoding.UTF8.GetString(buffer, 0, (int)outLen);
            normalized = joined.Split('\n');
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
