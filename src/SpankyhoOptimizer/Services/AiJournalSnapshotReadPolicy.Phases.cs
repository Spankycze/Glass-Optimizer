using System;
using System.IO;
using System.Text;

namespace SpankyhoOptimizer.Services;

internal static partial class AiJournalSnapshotReadPolicy
{

    internal static string RunStrictJournalEncodingSmokePhase()
    {
        const string fixture = "[\"služba\"]";
        static byte[] WithBom(byte[] bom, byte[] content)
        {
            var bytes = new byte[bom.Length + content.Length];
            Buffer.BlockCopy(bom, 0, bytes, 0, bom.Length);
            Buffer.BlockCopy(content, 0, bytes, bom.Length, content.Length);
            return bytes;
        }
        var valid = new (string Name, byte[] Bytes)[]
        {
            ("utf8", StrictUtf8.GetBytes(fixture)),
            ("utf8-bom", WithBom([0xEF, 0xBB, 0xBF], StrictUtf8.GetBytes(fixture))),
            ("utf16-le", WithBom([0xFF, 0xFE], StrictUtf16Le.GetBytes(fixture))),
            ("utf16-be", WithBom([0xFE, 0xFF], StrictUtf16Be.GetBytes(fixture))),
            ("utf32-le", WithBom([0xFF, 0xFE, 0, 0], StrictUtf32Le.GetBytes(fixture))),
            ("utf32-be", WithBom([0, 0, 0xFE, 0xFF], StrictUtf32Be.GetBytes(fixture)))
        };
        foreach (var test in valid)
            if (DecodeJournalText(test.Bytes) != fixture)
                throw new InvalidOperationException("Valid AI journal encoding rejected: " + test.Name);

        var malformed = new (string Name, byte[] Bytes)[]
        {
            ("utf8-invalid-continuation", [0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D]),
            ("utf8-truncated", [0x5B, 0xE2, 0x82]),
            ("utf16-le-orphan-surrogate", [0xFF, 0xFE, 0x00, 0xD8]),
            ("utf16-be-orphan-surrogate", [0xFE, 0xFF, 0xD8, 0x00]),
            ("utf32-le-invalid-codepoint", [0xFF, 0xFE, 0, 0, 0, 0, 0x11, 0]),
            ("utf32-be-invalid-codepoint", [0, 0, 0xFE, 0xFF, 0, 0x11, 0, 0]),
            ("utf32-truncated", [0xFF, 0xFE, 0, 0, 0x5B])
        };
        foreach (var test in malformed)
        {
            bool refused = false;
            try { _ = DecodeJournalText(test.Bytes); }
            catch (IOException) { refused = true; }
            if (!refused)
                throw new InvalidOperationException("Damaged AI journal bytes accepted: " + test.Name);
        }

        // Exercise the actual bounded FileStream path on a DISPOSABLE file;
        // never read or write the current user's durable AI ownership state.
        string testPath = Path.Combine(Path.GetTempPath(),
            "spanky-ai-encoding-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllBytes(testPath, valid[0].Bytes);
            if (ReadBoundedText(testPath) != fixture)
                throw new InvalidOperationException("Bounded AI journal reader changed valid bytes.");
            File.WriteAllBytes(testPath, malformed[0].Bytes);
            bool rejected = false;
            try { _ = ReadBoundedText(testPath); }
            catch (IOException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException("Bounded AI journal reader accepted invalid UTF-8.");
        }
        finally { try { File.Delete(testPath); } catch { } }
        if (File.Exists(testPath))
            throw new InvalidOperationException("Journal encoding smoke leaked disposable file.");
        return "AI_JOURNAL_STRICT_ENCODING_SMOKE_OK utf8=true legacyUtf16=true " +
            "legacyUtf32=true malformedRejected=true boundedRead=true systemWrites=0";
    }
}

