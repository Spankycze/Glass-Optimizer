using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryAiJournalCanReuseRejected(
        bool stampsEqual,
        DateTime lastAttemptUtc,
        DateTime nowUtc,
        out bool canReuse)
    {
        canReuse = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            int result = spanky_ai_journal_can_reuse_rejected(
                (byte)(stampsEqual ? 1 : 0),
                lastAttemptUtc.Ticks,
                nowUtc.Ticks);
            if (result is not (0 or 1))
                return false;
            canReuse = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiJournalDecodeStrictText(
        ReadOnlySpan<byte> bytes,
        out string text,
        out bool malformedUnicode)
    {
        text = string.Empty;
        malformedUnicode = false;
        if (!IsAvailable || Version < TweakJournalPolicyAbi)
            return false;
        try
        {
            byte emptySentinel = 0;
            ref byte inputRef = ref (bytes.IsEmpty
                ? ref emptySentinel
                : ref MemoryMarshal.GetReference(bytes));

            int initialCap = bytes.Length == 0 ? 0 : Math.Max(bytes.Length, 64);
            byte[]? buffer = initialCap == 0 ? null : new byte[initialCap];
            int status = spanky_ai_journal_decode_strict_utf8(
                ref inputRef,
                (nuint)bytes.Length,
                buffer,
                (nuint)initialCap,
                out nuint outLen);

            if (status == JournalDecodeBufferTooSmall)
            {
                if (outLen > int.MaxValue)
                    return false;
                buffer = new byte[(int)outLen];
                status = spanky_ai_journal_decode_strict_utf8(
                    ref inputRef,
                    (nuint)bytes.Length,
                    buffer,
                    outLen,
                    out outLen);
            }

            if (status == JournalDecodeMalformedUnicode)
            {
                malformedUnicode = true;
                return true;
            }
            if (status != JournalDecodeOk)
                return false;

            text = outLen == 0 || buffer is null
                ? string.Empty
                : Encoding.UTF8.GetString(buffer, 0, (int)outLen);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
