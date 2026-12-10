using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    // Pure memory-only boundary verification. Never uses the actual owner
    // journal. A MemoryStream may have more CAPACITY than stored bytes,
    // especially at 4097 bytes; neither hashes nor UTF-8 decode may see it.
    internal static bool RunBoundedJournalByteSliceSmoke()
    {
        foreach (int length in new[]
            { 1, 4095, 4096, 4097, 8191, 8192, MaxJournalBytes })
        {
            byte[] original = new byte[length];
            Array.Fill(original, (byte)'x');
            original[0] = (byte)'{';
            original[^1] = (byte)'}';
            using var source = new MemoryStream(original, writable: false);
            ArraySegment<byte> slice = ReadBoundedJournalBytes(source);
            if (slice.Count != original.Length ||
                !slice.AsSpan().SequenceEqual(original) ||
                !SHA256.HashData(slice.AsSpan())
                    .AsSpan().SequenceEqual(SHA256.HashData(original)) ||
                DecodeBoundedJournalText(slice) != Encoding.UTF8.GetString(original))
                return false;
        }
        // A seekable source may be positioned partway through a larger
        // stream; initial capacity and integrity must reflect REMAINING
        // bytes, not the total length or stale prefix contents.
        return RunBoundedJournalByteSliceSmokePhase();
    }

    // The ownership journal is persisted as UTF-8 without BOM. The exact
    // bytes checked for size are also written and hashed, so multibyte
    // identity characters never get an inconsistent byte-length check.
    private static byte[] SerializeBoundedJournalBytes(Journal journal)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(journal);
        if (bytes.Length > MaxJournalBytes)
            throw new InvalidDataException(
                "Refusing to persist AI journal larger than safe 256KiB limit");
        return bytes;
    }

    // Pure serialization regression: the new single UTF-8 payload must be
    // byte-for-byte compatible with the previous Serialize+WriteAllText
    // format. No real journal, registry, service, or disk writes occur.
    internal static bool RunUtf8JournalWriteParitySmoke()
    {
        DateTime at = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        string id = $"CurrentUser|Registry64|{run}|Česká hudba 😀";
        string ownerKey = Key("startup", id);
        var owner = new Owner("startup", id, "spotify", at, true,
            false, "Česká hudba 😀", "\"C:\\Apps\\Music.exe\"",
            run, 256, false);
        var journal = new Journal(
            new Dictionary<string, Owner> { [ownerKey] = owner },
            new Dictionary<string, FeedbackOutcome>
            {
                [ownerKey] = new FeedbackOutcome(at, "deferred-until-next-startup",
                    0, AppKey: "spotify")
            });
        string legacyText = JsonSerializer.Serialize(journal);
        byte[] newBytes = SerializeBoundedJournalBytes(journal);
        if (!newBytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(legacyText)) ||
            newBytes.Length != Encoding.UTF8.GetByteCount(legacyText) ||
            newBytes.Length == 0)
            return false;
        using var uiView = new MemoryStream(newBytes, writable: false);
        if (ReadBoundedJournalText(uiView) != legacyText) return false;
        using var valid = new MemoryStream(newBytes, writable: false);
        var loaded = ReadBoundedJournalPayload(valid);
        if (loaded.Text != legacyText ||
            !MatchesJournalDigest(loaded.Digest, SHA256.HashData(newBytes)) ||
            DeserializeJournalStrict(loaded.Text) is not { Owned.Count: 1 } ||
            !HasValidOwnedJournal(DeserializeJournalStrict(loaded.Text)?.Owned))
            return false;

        // BOM-bearing external legacy journals remain readable while new
        // writes are deterministic UTF-8 without a BOM.
        byte[] withBom = new byte[newBytes.Length + 3];
        return RunUtf8JournalWriteParitySmokePhase(ownerKey, owner, journal, legacyText, newBytes, withBom);
    }

    // No live registry/SCM/filesystem calls: both retention modes must
    // evict expired/old outcomes without losing an active owned rollback
    // record or a still-measured passive A2 reference.


    // Oracle parity: the previous stable LINQ pipeline is retained only
    // inside this deterministic in-memory test, never on the UI hot path.
    internal static bool RunFeedbackTopThreeParitySmoke()
    {
        return RunFeedbackTopThreeParitySmokePhase();
    }

    // UI projection is pure and NEVER reads real Windows resources.

}
