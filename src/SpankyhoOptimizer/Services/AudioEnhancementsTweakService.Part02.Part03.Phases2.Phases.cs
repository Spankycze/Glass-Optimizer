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

    private static (bool OversizedRejected, bool TruncatedRejected, bool InvalidEncodingRejected, bool Utf16LeRejected, bool Utf16BeRejected, bool Utf8BomAccepted) CheckAudioBoundedJournalFileCasesPhase(string valid)
    {
        // File-only smoke; no access to ProgramData or audio registry.
        string testFile = Path.Combine(Path.GetTempPath(),
            "SpankyAudioJournalSmoke-" + Guid.NewGuid().ToString("N") + ".json");
        bool oversizedRejected = false, truncatedRejected = false;
        bool invalidEncodingRejected = false, utf16LeRejected = false;
        bool utf16BeRejected = false, utf8BomAccepted = false;
        try
        {
            File.WriteAllText(testFile, valid, new UTF8Encoding(false, true));
            if (ReadJournalFile(testFile).Length != 1)
                throw new InvalidOperationException("Bounded audio journal rejected valid JSON.");
            // Optional UTF-8 BOM is accepted; other BOM encodings must not
            // silently bypass the strict UTF-8 journal requirement.
            File.WriteAllBytes(testFile,
                new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(valid)).ToArray());
            utf8BomAccepted = ReadJournalFile(testFile).Length == 1;
            File.WriteAllBytes(testFile,
                Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(valid)).ToArray());
            try { _ = ReadJournalFile(testFile); }
            catch (InvalidDataException) { utf16LeRejected = true; }
            File.WriteAllBytes(testFile,
                Encoding.BigEndianUnicode.GetPreamble().Concat(
                    Encoding.BigEndianUnicode.GetBytes(valid)).ToArray());
            try { _ = ReadJournalFile(testFile); }
            catch (InvalidDataException) { utf16BeRejected = true; }
            File.WriteAllText(testFile, valid[..^1], new UTF8Encoding(false, true));
            try { _ = ReadJournalFile(testFile); }
            catch (InvalidDataException) { truncatedRejected = true; }
            // Exactly 512 KiB is legal for complete JSON.
            int padding = MaxJournalBytes - Encoding.UTF8.GetByteCount(valid);
            File.WriteAllText(testFile, valid + new string(' ', padding),
                new UTF8Encoding(false, true));
            if (ReadJournalFile(testFile).Length != 1)
                throw new InvalidOperationException("Exact-limit audio journal was rejected.");
            using (var file = new FileStream(testFile, FileMode.Open,
                FileAccess.Write, FileShare.None))
                file.SetLength(MaxJournalBytes + 1);
            try { _ = ReadJournalFile(testFile); }
            catch (InvalidDataException) { oversizedRejected = true; }
            // Locked readers must prevent a concurrent writer from replacing
            // a validated JSON body while the restore owns its file handle.
            using (var readerLock = new FileStream(testFile, FileMode.Open,
                FileAccess.Read, FileShare.Read))
            {
                bool writeDenied = false;
                try
                {
                    using var writer = new FileStream(testFile, FileMode.Open,
                        FileAccess.Write, FileShare.ReadWrite);
                }
                catch (IOException) { writeDenied = true; }
                if (!writeDenied)
                    throw new InvalidOperationException("Audio journal read allowed concurrent mutation.");
            }
            File.WriteAllBytes(testFile, new byte[] { (byte)'[', 0xFF, (byte)']' });
            try { _ = ReadJournalFile(testFile); }
            catch (InvalidDataException) { invalidEncodingRejected = true; }
        }
        finally { if (File.Exists(testFile)) File.Delete(testFile); }
        if (!oversizedRejected || !truncatedRejected || !invalidEncodingRejected ||
            !utf8BomAccepted || !utf16LeRejected || !utf16BeRejected)
            throw new InvalidOperationException("UTF-8-only bounded audio journal file safety regressed.");
        return (oversizedRejected, truncatedRejected, invalidEncodingRejected, utf16LeRejected, utf16BeRejected, utf8BomAccepted);
    }
}

