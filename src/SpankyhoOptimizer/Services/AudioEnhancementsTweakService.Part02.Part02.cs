using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{
    private static OriginalValue[] ReadJournal() => ReadJournalFile(JournalPath);

    private static InvalidDataException CreateJournalInvalidDataException(int statusCode) =>
        statusCode switch
        {
            RustNativeCore.AudioJournalErrOversized =>
                new InvalidDataException("Audio Enhancements ownership journal is oversized."),
            RustNativeCore.AudioJournalErrInvalidUtf8 =>
                new InvalidDataException("Audio Enhancements ownership journal must use valid UTF-8 text."),
            RustNativeCore.AudioJournalErrInvalidJson =>
                new InvalidDataException("Audio Enhancements ownership journal contains invalid JSON."),
            RustNativeCore.AudioJournalErrInvalidCount =>
                new InvalidDataException("Audio Enhancements ownership journal has invalid count."),
            RustNativeCore.AudioJournalErrEntryNotObject =>
                new InvalidDataException("Audio Enhancements journal entry must be an object."),
            RustNativeCore.AudioJournalErrDuplicateOrUnexpectedField =>
                new InvalidDataException("Audio Enhancements journal has duplicate or unexpected fields."),
            RustNativeCore.AudioJournalErrMissingOrInvalidField =>
                new InvalidDataException("Audio Enhancements journal has missing or invalid original values."),
            RustNativeCore.AudioJournalErrInconsistentMissingOriginal =>
                new InvalidDataException("Audio Enhancements journal has an inconsistent missing original."),
            _ =>
                new InvalidDataException("Audio Enhancements journal contains an unsafe or duplicate endpoint.")
        };

    private static OriginalValue[] ConvertNativeJournalEntries(
        RustNativeCore.AudioJournalEntryRecord[] nativeEntries)
    {
        var result = new OriginalValue[nativeEntries.Length];
        for (int i = 0; i < nativeEntries.Length; i++)
        {
            var e = nativeEntries[i];
            result[i] = new OriginalValue(e.Path, e.Existed, e.Value);
        }
        return result;
    }

    // Read and validate the SAME opened file handle. A separate FileInfo
    // length check followed by File.ReadAllText could inspect different
    // files across an atomic rename. Share only reads while validating.
    private static OriginalValue[] ReadJournalFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, 4096, FileOptions.SequentialScan);
        if (stream.Length > MaxJournalBytes)
            throw new InvalidDataException("Audio Enhancements ownership journal is oversized.");
        // Do not auto-detect UTF-16/UTF-32 via BOM: ownership journals are
        // UTF-8 only. Read the already bounded bytes through this same locked
        // handle, then accept at most an optional UTF-8 BOM.
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (RustNativeCore.TryAudioParseJournalBytes(
                bytes, allowUtf8Bom: true, out var nativeEntries, out int statusCode))
        {
            if (statusCode != RustNativeCore.AudioJournalOk)
                throw CreateJournalInvalidDataException(statusCode);
            return ConvertNativeJournalEntries(nativeEntries!);
        }

        int offset = bytes.Length >= 3 && bytes[0] == 0xEF &&
            bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            string json = new UTF8Encoding(false, true).GetString(
                bytes, offset, bytes.Length - offset);
            return ParseJournal(json);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException(
                "Audio Enhancements ownership journal must use valid UTF-8 text.", ex);
        }
    }

    // Deserialize strictly: record positional defaults could otherwise turn
    // a missing Existed/Value field into false/0 and later DELETE an audio
    // property whose true original value is unknown.
    private static OriginalValue[] ParseJournal(string json)
    {
        if (json is not null)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(json);
            if (RustNativeCore.TryAudioParseJournalBytes(
                    utf8, allowUtf8Bom: false, out var nativeEntries, out int statusCode))
            {
                if (statusCode != RustNativeCore.AudioJournalOk)
                    throw CreateJournalInvalidDataException(statusCode);
                return ConvertNativeJournalEntries(nativeEntries!);
            }
        }

        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Audio Enhancements ownership journal contains invalid JSON.", ex);
        }
        using (document)
        {
            JsonElement array = document.RootElement;
            if (array.ValueKind != JsonValueKind.Array ||
                array.GetArrayLength() is 0 or > 1024)
                throw new InvalidDataException("Audio Enhancements ownership journal has invalid count.");

            var entries = new List<OriginalValue>(array.GetArrayLength());
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement element in array.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Audio Enhancements journal entry must be an object.");
                var fields = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonProperty field in element.EnumerateObject())
                {
                    if (!fields.Add(field.Name) ||
                        field.Name is not ("Path" or "Existed" or "Value"))
                        throw new InvalidDataException("Audio Enhancements journal has duplicate or unexpected fields.");
                }
                if (fields.Count != 3 ||
                    !element.TryGetProperty("Path", out JsonElement pathElement) ||
                    pathElement.ValueKind != JsonValueKind.String ||
                    !element.TryGetProperty("Existed", out JsonElement existedElement) ||
                    existedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    !element.TryGetProperty("Value", out JsonElement valueElement) ||
                    valueElement.ValueKind != JsonValueKind.Number ||
                    !valueElement.TryGetInt32(out int originalValue))
                    throw new InvalidDataException("Audio Enhancements journal has missing or invalid original values.");

                if (!existedElement.GetBoolean() && originalValue != 0)
                    throw new InvalidDataException(
                        "Audio Enhancements journal has an inconsistent missing original.");
                string? path = pathElement.GetString();
                if (!AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(path) ||
                    !seenPaths.Add(path!))
                    throw new InvalidDataException("Audio Enhancements journal contains an unsafe or duplicate endpoint.");
                entries.Add(new OriginalValue(path!, existedElement.GetBoolean(), originalValue));
            }
            return entries.ToArray();
        }
    }

    private static void WriteJournal(List<OriginalValue> originals)
    {
        WriteAheadOwnershipJournal.CreateNew(
            JournalPath, JsonSerializer.SerializeToUtf8Bytes(originals));
    }
}
