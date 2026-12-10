using System;
using System.IO;
using System.Text;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Read a bounded ownership snapshot only when file metadata is stable
/// across the read. Atomic replacements are allowed one retry, never a
/// partially committed ownership record. Caller decides fail-closed action.
/// </summary>
internal static partial class AiJournalSnapshotReadPolicy
{
    // Invalid UTF bytes must NEVER be replaced with U+FFFD in an ownership
    // journal: that could silently alter a service, task or driver identity.
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly Encoding StrictUtf16Le = new UnicodeEncoding(false, true, true);
    private static readonly Encoding StrictUtf16Be = new UnicodeEncoding(true, true, true);
    private static readonly Encoding StrictUtf32Le = new UTF32Encoding(false, true, true);
    private static readonly Encoding StrictUtf32Be = new UTF32Encoding(true, true, true);

    internal const int MaximumReadAttempts = 2;
    internal static readonly TimeSpan RejectedCacheTtl = TimeSpan.FromSeconds(15);

    internal static bool CanReuseRejected(
        FileMetadataStamp rejectedStamp, FileMetadataStamp currentStamp,
        DateTime lastAttemptUtc, DateTime nowUtc)
    {
        bool stampsEqual = rejectedStamp == currentStamp;
        if (RustNativeCore.TryAiJournalCanReuseRejected(
            stampsEqual, lastAttemptUtc, nowUtc, out bool nativeCanReuse))
            return nativeCanReuse;
        return stampsEqual &&
            nowUtc >= lastAttemptUtc &&
            nowUtc - lastAttemptUtc < RejectedCacheTtl;
    }

    internal static bool TryReadStable(
        string path, ReusableFileMetadata metadata,
        FileMetadataStamp firstStamp,
        out AiSystemRuntimeItemState[] result,
        out FileMetadataStamp acceptedStamp)
    {
        result = Array.Empty<AiSystemRuntimeItemState>();
        acceptedStamp = firstStamp;

        for (int attempt = 0; attempt < MaximumReadAttempts; attempt++)
        {
            if (!acceptedStamp.Exists ||
                !AiWriteAheadSerializationPolicy.MayReadJournalFile(acceptedStamp.Length))
                return false;

            string text;
            try
            {
                text = ReadBoundedText(path);
            }
            catch (IOException)
            {
                // If a rename happened during open, the second attempt
                // observes the new metadata. Do not spin indefinitely.
                acceptedStamp = metadata.Read();
                continue;
            }

            FileMetadataStamp after = metadata.Read();
            if (after != acceptedStamp)
            {
                acceptedStamp = after;
                continue;
            }

            if (!AiWriteAheadSerializationPolicy.TryDecodeJournal(text, out result))
                return false;

            acceptedStamp = after;
            return true;
        }
        return false;
    }

    // No first-install lost-update race: create-only atomic move refuses
    // to replace an ownership file another process created meanwhile.
    // Subsequent updates retain the established atomic replacement contract.
    internal static void CommitSnapshot(
        string preparedTemp, string durablePath, bool initiallyAbsent) =>
        File.Move(preparedTemp, durablePath, overwrite: !initiallyAbsent);

    internal static string ReadBoundedText(string path)
    {
        // File size may grow AFTER the external metadata check. Read exactly
        // the length of the opened file handle instead of unbounded
        // File.ReadAllText, and keep rename compatibility with the writer.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
        long size = file.Length;
        if (!AiWriteAheadSerializationPolicy.MayReadJournalFile(size))
            throw new IOException("AI ownership snapshot changed to an out-of-bounds file.");

        var bytes = new byte[(int)size];
        file.ReadExactly(bytes);
        return DecodeJournalText(bytes);
    }

    // Legacy UTF-16/UTF-32 BOM files remain readable, but no encoding is
    // allowed to silently substitute malformed bytes or Unicode surrogates.
    internal static string RunStrictJournalEncodingSmoke()
    {
        return RunStrictJournalEncodingSmokePhase();
    }

    internal static string DecodeJournalText(ReadOnlySpan<byte> bytes)
    {
        if (RustNativeCore.TryAiJournalDecodeStrictText(
            bytes, out string nativeText, out bool malformedUnicode))
        {
            if (malformedUnicode)
                throw new IOException("AI ownership journal contains malformed Unicode; refusing recovery snapshot.");
            return nativeText;
        }

        Encoding encoding = StrictUtf8;
        int offset = 0;
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE &&
            bytes[2] == 0 && bytes[3] == 0)
            (encoding, offset) = (StrictUtf32Le, 4);
        else if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 &&
                 bytes[2] == 0xFE && bytes[3] == 0xFF)
            (encoding, offset) = (StrictUtf32Be, 4);
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            (encoding, offset) = (StrictUtf16Le, 2);
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            (encoding, offset) = (StrictUtf16Be, 2);
        else if (bytes.Length >= 3 && bytes[0] == 0xEF &&
                 bytes[1] == 0xBB && bytes[2] == 0xBF)
            offset = 3;
        try
        {
            return encoding.GetString(bytes[offset..]);
        }
        catch (DecoderFallbackException ex)
        {
            throw new IOException("AI ownership journal contains malformed Unicode; refusing recovery snapshot.", ex);
        }
    }
}
