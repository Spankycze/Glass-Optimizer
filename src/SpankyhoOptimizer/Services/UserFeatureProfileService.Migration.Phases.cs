using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    internal static string RunMigrationSafetySmokePhase(string root)
    {
        try
        {
            string oldPath = Path.Combine(root, "legacy", "user-feature-profile.json");
            string newPath = Path.Combine(root, "current", "user-feature-profile.json");
            Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);

            // Malformed JSON must NEVER be promoted and its only copy deleted.
            File.WriteAllText(oldPath, "{broken-json");
            bool invalidRejected = false;
            try { _ = MigrateLegacyProfile(oldPath, newPath); }
            catch (JsonException) { invalidRejected = true; }
            if (!invalidRejected || !File.Exists(oldPath) || File.Exists(newPath) ||
                File.ReadAllText(oldPath) != "{broken-json")
                throw new InvalidOperationException(
                    "Invalid legacy feature profile was destroyed during migration.");

            // Syntactically valid JSON can still contain an unusable profile.
            File.WriteAllText(oldPath, "{\"KeepFeatures\":null,\"UpdatedUtc\":\"2026-10-21T00:00:00Z\"}");
            bool invalidShapeRejected = false;
            try { _ = MigrateLegacyProfile(oldPath, newPath); }
            catch (InvalidDataException) { invalidShapeRejected = true; }
            if (!invalidShapeRejected || !File.Exists(oldPath) || File.Exists(newPath))
                throw new InvalidOperationException(
                    "Semantically invalid legacy preferences were promoted or destroyed.");

            // An external/legacy profile must not bypass the bounded,
            // lossless decoding rules or lose its only recoverable copy.
            foreach (byte[] raw in new[]
            {
                Enumerable.Repeat((byte)' ', MaxProfileBytes + 1).ToArray(),
                new byte[] { 0x7B, 0x22, 0xFF, 0x22, 0x7D }
            })
            {
                File.WriteAllBytes(oldPath, raw);
                bool denied = false;
                try { EnsureMigratedFromPaths(oldPath, newPath, log: false); }
                catch (InvalidOperationException) { denied = true; }
                if (!denied || File.Exists(newPath) ||
                    !File.ReadAllBytes(oldPath).SequenceEqual(raw) ||
                    Directory.Exists(Path.GetDirectoryName(newPath)!) &&
                    Directory.GetFiles(Path.GetDirectoryName(newPath)!, "*.tmp").Length != 0)
                    throw new InvalidOperationException(
                        "Oversized/invalid-UTF8 legacy profile was altered or migrated.");
            }

            var original = new UserFeatureProfile(new[] { "updates", "store", "keepapp:discord" },
                new DateTime(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(oldPath, JsonSerializer.Serialize(original));
            bool migrated = MigrateLegacyProfile(oldPath, newPath);
            if (!migrated || File.Exists(oldPath) || !File.Exists(newPath))
                throw new InvalidOperationException("Valid legacy profile did not migrate.");
            var current = JsonSerializer.Deserialize<UserFeatureProfile>(File.ReadAllText(newPath));
            if (current == null ||
                !current.KeepFeatures.SequenceEqual(original.KeepFeatures, StringComparer.Ordinal) ||
                current.UpdatedUtc != original.UpdatedUtc)
                throw new InvalidOperationException("Migrated feature preferences differ from original.");

            // An already-current profile takes precedence even if an old
            // legacy file reappears after a failed cleanup or update.
            File.WriteAllText(oldPath, "{broken-json");
            if (MigrateLegacyProfile(oldPath, newPath) ||
                File.ReadAllText(newPath) != JsonSerializer.Serialize(original) ||
                !File.Exists(oldPath) ||
                Directory.GetFiles(Path.GetDirectoryName(newPath)!, "*.tmp").Length != 0)
                throw new InvalidOperationException(
                    "Existing current profile was overwritten or migration staging leaked.");

            return "FEATURE_PROFILE_MIGRATION_SMOKE_OK invalidOriginalPreserved=true " +
                   "invalidShapePreserved=true boundedLegacyRejected=2 " +
                   "invalidUtf8OriginalBytesPreserved=true validMigrated=true existingCurrentPreserved=true " +
                   "noStagingLeaks=true realUserFilesTouched=0";
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
