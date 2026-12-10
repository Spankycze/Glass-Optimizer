using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TrySafePresetNormalizeExclusionsPhase(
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

