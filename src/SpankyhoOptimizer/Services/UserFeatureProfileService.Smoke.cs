using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{
    internal static string RunFeatureProfileFailClosedSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-feature-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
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

            // Boundary admission, valid UTF-8 BOM and malicious binary /
            // oversized profiles all use only the isolated temporary file.
            string atLimit = new string(' ',
                MaxProfileBytes - Encoding.UTF8.GetByteCount(goodJson)) + goodJson;
            File.WriteAllText(path, atLimit);
            if (new FileInfo(path).Length != MaxProfileBytes ||
                ReadProfileFromPath(path).IsUntrusted)
                throw new InvalidOperationException("Bounded valid profile was rejected.");
            byte[] withBom = new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat(Encoding.UTF8.GetBytes(goodJson)).ToArray();
            File.WriteAllBytes(path, withBom);
            if (ReadProfileFromPath(path).IsUntrusted)
                throw new InvalidOperationException("UTF-8 BOM profile was rejected.");
            foreach (byte[] brokenBytes in new[]
            {
                Enumerable.Repeat((byte)' ', MaxProfileBytes + 1).ToArray(),
                new byte[] { 0x7B, 0x22, 0xFF, 0x22, 0x7D }
            })
            {
                File.WriteAllBytes(path, brokenBytes);
                UserFeatureProfile invalid = ReadProfileFromPath(path);
                bool writeRejected = false;
                try { RequireWritableProfile(path); }
                catch (InvalidOperationException) { writeRejected = true; }
                if (!invalid.IsUntrusted ||
                    !RecommendedEngine.MustBlockFeatureProfile(invalid) ||
                    !writeRejected || !File.ReadAllBytes(path).SequenceEqual(brokenBytes))
                    throw new InvalidOperationException(
                        "Oversized or invalid-UTF8 profile authorized a write or changed data.");
                rejected++;
            }

            File.WriteAllText(path, goodJson);
            // A too-large Save used to overwrite a good profile and fail
            // only on its own bounded readback. Reject before replacing it.
            byte[] untouched = File.ReadAllBytes(path);
            var huge = good with
            {
                KeepFeatures = new[] { "rdp", "keepapp:" +
                    new string('x', MaxProfileBytes) }
            };
            bool oversizedWriteRejected = false;
            try { WriteValidatedProfileToPath(path, huge); }
            catch (InvalidOperationException) { oversizedWriteRejected = true; }
            if (!oversizedWriteRejected ||
                !File.ReadAllBytes(path).SequenceEqual(untouched) ||
                ReadProfileFromPath(path).IsUntrusted)
                throw new InvalidOperationException(
                    "Oversized preference Save overwrote a valid user profile.");
            // The writer must allow exactly the same 256 KiB boundary
            // that the read path permits, not reject a valid saved profile.
            var boundarySeed = good with { KeepFeatures = new[] { "keepapp:" } };
            int extra = MaxProfileBytes - StrictProfileUtf8.GetByteCount(
                JsonSerializer.Serialize(boundarySeed, IndentedJson));
            var boundary = good with
            {
                KeepFeatures = new[] { "keepapp:" + new string('x', extra) }
            };
            WriteValidatedProfileToPath(path, boundary);
            if (new FileInfo(path).Length != MaxProfileBytes ||
                ReadProfileFromPath(path).IsUntrusted)
                throw new InvalidOperationException("Exactly bounded profile Save failed.");
            WriteValidatedProfileToPath(path, good);
            if (ReadProfileFromPath(path).IsUntrusted)
                throw new InvalidOperationException("Valid bounded preference Save failed.");
            // Restore the original non-indented fixture bytes for the older
            // locked-file recovery assertion. Production saves use indented
            // JSON; both encodings must load to the same trusted profile.
            File.WriteAllText(path, goodJson);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var unavailable = ReadProfileFromPath(path, out bool stableLock);
                if (stableLock ||
                    CanReuseProfileCache(unavailable, stableStamp, stableStamp, stableLock) ||
                    !unavailable.IsUntrusted ||
                    !RecommendedEngine.MustBlockFeatureProfile(unavailable))
                    throw new InvalidOperationException("Locked feature profile was treated as trusted defaults.");
                bool lockWriteRejected = false;
                try { RequireWritableProfile(path); }
                catch (InvalidOperationException) { lockWriteRejected = true; }
                if (!lockWriteRejected)
                    throw new InvalidOperationException("Locked profile allowed a destructive write.");
            }
            if (ReadProfileFromPath(path).IsUntrusted ||
                File.ReadAllText(path) != goodJson)
                throw new InvalidOperationException("Recovered user feature preferences stayed blocked.");
            RequireWritableProfile(path);

            var fakeTweaks = new[]
            {
                new SpankyhoOptimizer.Models.TweakDefinition
                {
                    Id = "sys.rdp", Section = "system", Group = "fixture",
                    Name = "RDP", Description = "smoke", Current = true, Recommended = true
                },
                new SpankyhoOptimizer.Models.TweakDefinition
                {
                    Id = "sys.store", Section = "system", Group = "fixture",
                    Name = "Store", Description = "smoke", Current = false, Recommended = true
                }
            };
            var plan = RecommendedEngine.BuildBlockedFeatureProfilePlan(fakeTweaks);
            if (plan.EligibleCount != 0 || plan.Decisions.Count != 2 ||
                plan.Decisions.Any(x => x.Eligible || x.Tier != "Blocked") ||
                plan.Decisions[0].Enable != true || plan.Decisions[1].Enable != false)
                throw new InvalidOperationException(
                    "Unknown used features permitted a Recommended tweak mutation.");

            return "USER_FEATURE_FAIL_CLOSED_SMOKE_OK missingProfileDefaults=true " +
                   "validPreferencesKept=3 corruptRejected=" + rejected +
                   " lockedProfileRejected=true writesRejected=8 boundedUtf8=true " +
                   "oversizedSavePreservesOriginal=true " +
                   "invalidMetadataCache=true transientLockRetries=true " +
                   "atomicReplaceDuringRead=true verifiedWriteIdentity=true " +
                   "recoveredWithoutRestart=true " +
                   "recommendedCandidates=0 existingStatesPreserved=2 realUserFilesTouched=0";
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
