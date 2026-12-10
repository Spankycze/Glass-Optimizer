using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryAudioParseJournalBytesPhase(
        byte[] input,
        bool allowUtf8Bom,
        out AudioJournalEntryRecord[]? entries,
        out int statusCode)
    {
        entries = null;
        statusCode = -1;
        if (input is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            byte bomFlag = (byte)(allowUtf8Bom ? 1 : 0);
            byte[] buffer = new byte[4096];
            nint written = spanky_audio_parse_journal_utf8(
                input, (nuint)input.Length, bomFlag, buffer, (nuint)buffer.Length, out int status);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 2 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_audio_parse_journal_utf8(
                    input, (nuint)input.Length, bomFlag, buffer, (nuint)buffer.Length, out status);
            }
            if (written < 0 || status < AudioJournalOk || status > AudioJournalErrUnsafeOrDuplicateEndpoint)
                return false;

            statusCode = status;
            if (status != AudioJournalOk)
                return true;

            string formatted = written == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, (int)written);
            string[] lines = formatted.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var parsed = new List<AudioJournalEntryRecord>(lines.Length);
            foreach (string line in lines)
            {
                string[] cols = line.Split('\t');
                if (cols.Length != 3 ||
                    cols[1] is not ("0" or "1") ||
                    !int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    return false;
                parsed.Add(new AudioJournalEntryRecord(cols[0], cols[1] == "1", value));
            }
            entries = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

