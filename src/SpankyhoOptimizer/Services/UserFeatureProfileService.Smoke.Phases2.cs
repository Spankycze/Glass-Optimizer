using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    private static int CheckFeatureProfileBoundaryCases(string path, string goodJson, int rejected)
    {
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
        return rejected;
    }

    private static void CheckFeatureProfileOversizedSaveCases(string path, UserFeatureProfile good)
    {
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
    }

    private static void CheckFeatureProfileBoundaryWriteCases(string path, UserFeatureProfile good, string goodJson, FileMetadataStamp stableStamp)
    {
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
    }
}

