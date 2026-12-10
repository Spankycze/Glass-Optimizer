using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    private static (string Path, UserFeatureProfile Good, string GoodJson, UserFeatureProfile Loaded, FileMetadataStamp StableStamp) CheckFeatureProfileSetupCases(string root)
    {
            string path = Path.Combine(root, "user-feature-profile.json");
            var firstRun = ReadProfileFromPath(path);
            if (firstRun.IsUntrusted ||
                !firstRun.Keeps("updates") || !firstRun.Keeps("store"))
                throw new InvalidOperationException("Missing first-run profile did not retain defaults.");

            var good = new UserFeatureProfile(
                new[] { "updates", "rdp", "keepapp:discord" },
                new DateTime(2026, 10, 21, 3, 0, 0, DateTimeKind.Utc));
            string goodJson = JsonSerializer.Serialize(good);
            File.WriteAllText(path, goodJson);
            var loaded = ReadProfileFromPath(path);
            if (loaded.IsUntrusted || !loaded.Keeps("rdp") ||
                !loaded.Keeps("keepapp:discord"))
                throw new InvalidOperationException("Valid used-feature preferences changed.");
            var stableStamp = new FileMetadataStamp(true,
                new DateTime(2026, 10, 26, 20, 0, 0, DateTimeKind.Utc),
                Encoding.UTF8.GetByteCount(goodJson),
                new DateTime(2026, 10, 26, 19, 0, 0, DateTimeKind.Utc),
                FileIdentity: 7);
            if (!CanReuseProfileCache(loaded, stableStamp, stableStamp, false) ||
                !HasVerifiedEditSnapshot(loaded, stableStamp, stableStamp, false) ||
                HasVerifiedEditSnapshot(loaded, stableStamp with { FileIdentity = 0 },
                    stableStamp with { FileIdentity = 0 }, false) ||
                HasVerifiedEditSnapshot(loaded, stableStamp,
                    stableStamp with { FileIdentity = stableStamp.FileIdentity + 1 }, false) ||
                HasVerifiedEditSnapshot(loaded, stableStamp with { Exists = false },
                    stableStamp with { Exists = false }, true) ||
                HasVerifiedEditSnapshot(UntrustedProfile(), stableStamp, stableStamp, false) ||
                HasVerifiableProfileIdentity(stableStamp with { FileIdentity = 0 }) ||
                CanReuseProfileCache(loaded, stableStamp with { FileIdentity = 0 },
                    stableStamp with { FileIdentity = 0 }, false))
                throw new InvalidOperationException(
                    "Unverified physical identity was trusted as a stable KEEP snapshot.");
        return (path, good, goodJson, loaded, stableStamp);
    }

    private static ReusableFileMetadata CheckFeatureProfileAtomicReplaceCases(string path, string goodJson)
    {
            // External GUI/RuntimeHost can atomically replace a KEEP choice
            // with a DIFFERENT same-length JSON during a coarse mtime tick.
            // File identity must invalidate the cached trusted profile even
            // when LastWriteUtc and Length remain exactly equal.
            DateTime sharedWriteTime = new(2025, 10, 21, 3, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, sharedWriteTime);
            File.SetCreationTimeUtc(path,
                new DateTime(2025, 10, 20, 3, 0, 0, DateTimeKind.Utc));
            var cachedMetadata = new ReusableFileMetadata(path,
                trackFileIdentity: true);
            FileMetadataStamp beforeReplacement = cachedMetadata.Read();
            string nextJson = goodJson.Replace("rdp", "gpu", StringComparison.Ordinal);
            if (nextJson == goodJson || nextJson.Length != goodJson.Length)
                throw new InvalidOperationException("Metadata collision fixture is invalid.");
            // Hold a real read handle across the atomic replacement. Readers
            // see their coherent old snapshot; writers must not get sharing
            // violations simply because the UI was reading preferences.
            using (var heldReader = new FileStream(path, FileMode.Open,
                FileAccess.Read, ProfileReadShare))
            {
                AtomicFileService.WriteText(path, nextJson);
                using var oldBytes = new MemoryStream();
                heldReader.CopyTo(oldBytes);
                if (!oldBytes.ToArray().SequenceEqual(Encoding.UTF8.GetBytes(goodJson)))
                    throw new InvalidOperationException(
                        "Atomic preference replacement changed bytes in an active reader.");
            }
            File.SetLastWriteTimeUtc(path, sharedWriteTime);
            FileMetadataStamp afterReplacement = cachedMetadata.Read();
            if (!beforeReplacement.Exists ||
                beforeReplacement.Length != afterReplacement.Length ||
                beforeReplacement.LastWriteUtc != afterReplacement.LastWriteUtc ||
                beforeReplacement.FileIdentity == 0 ||
                afterReplacement.FileIdentity == 0 ||
                beforeReplacement.FileIdentity == afterReplacement.FileIdentity ||
                beforeReplacement == afterReplacement ||
                !ReadProfileFromPath(path).Keeps("gpu"))
                throw new InvalidOperationException(
                    "Same-length/same-mtime external preference update was not detected.");
        return cachedMetadata;
    }

    private static void CheckFeatureProfileExclusiveWriterCases(string path, string goodJson, ReusableFileMetadata cachedMetadata, UserFeatureProfile loaded, FileMetadataStamp stableStamp)
    {
            File.WriteAllText(path, goodJson);
            // An exclusive writer may temporarily prevent the native
            // physical-ID probe without hiding FileInfo metadata. Such a
            // snapshot must NOT validate a cached KEEP consent.
            using (var exclusive = new FileStream(path, FileMode.Open,
                FileAccess.ReadWrite, FileShare.None))
            {
                FileMetadataStamp inaccessible = cachedMetadata.Read();
                if (!inaccessible.Exists || inaccessible.FileIdentity != 0 ||
                    HasVerifiableProfileIdentity(inaccessible) ||
                    HasVerifiedEditSnapshot(loaded, inaccessible, inaccessible, false) ||
                    CanReuseProfileCache(loaded, inaccessible, inaccessible, false))
                    throw new InvalidOperationException(
                        "Unverified native file identity authorized cached KEEP preferences.");
            }
            if (!HasVerifiableProfileIdentity(cachedMetadata.Read()))
                throw new InvalidOperationException(
                    "Native profile identity stayed inaccessible after writer released the file.");
    }

    private static int CheckFeatureProfileRejectedCases(string path, FileMetadataStamp stableStamp)
    {
            int rejected = 0;
            foreach (string broken in new[]
            {
                "{broken",
                "null",
                "{\"KeepFeatures\":null,\"UpdatedUtc\":\"2026-10-21T03:00:00Z\"}",
                "{\"KeepFeatures\":[null],\"UpdatedUtc\":\"2026-10-21T03:00:00Z\"}",
                "{\"KeepFeatures\":[\" \"],\"UpdatedUtc\":\"2026-10-21T03:00:00Z\"}"
            })
            {
                File.WriteAllText(path, broken);
                var bad = ReadProfileFromPath(path, out bool stableInvalid);
                var corruptStamp = new FileMetadataStamp(true, stableStamp.LastWriteUtc,
                    Encoding.UTF8.GetByteCount(broken), stableStamp.CreationUtc,
                    stableStamp.FileIdentity);
                if (!stableInvalid ||
                    !CanReuseProfileCache(bad, corruptStamp, corruptStamp, stableInvalid) ||
                    CanReuseProfileCache(bad, corruptStamp with { Length = corruptStamp.Length + 1 },
                        corruptStamp, stableInvalid) ||
                    CanReuseProfileCache(bad, corruptStamp with
                        { LastWriteUtc = corruptStamp.LastWriteUtc.AddSeconds(1) },
                        corruptStamp, stableInvalid) ||
                    !bad.IsUntrusted || !RecommendedEngine.MustBlockFeatureProfile(bad) ||
                    bad.Keeps("rdp") || File.ReadAllText(path) != broken)
                    throw new InvalidOperationException(
                        "Corrupted feature profile silently enabled Recommended or lost original data.");
                bool writeRejected = false;
                try { RequireWritableProfile(path); }
                catch (InvalidOperationException) { writeRejected = true; }
                if (!writeRejected || File.ReadAllText(path) != broken)
                    throw new InvalidOperationException("Corrupt profile was writable or overwritten.");
                rejected++;
            }
        return rejected;
    }
}

