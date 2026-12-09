using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{
    internal static string RunMigrationSafetySmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-feature-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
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

    private static bool MigrateLegacyProfile(string legacy, string destination)
    {
        if (File.Exists(destination) || !File.Exists(legacy)) return false;

        // Apply the SAME byte and strict-UTF8 bounds during first-run legacy
        // migration as ordinary reads. An oversized/invalid original must
        // stay untouched rather than bypassing the steady-state protection.
        string contents = ReadBoundedProfileJson(legacy);
        UserFeatureProfile profile = JsonSerializer.Deserialize<UserFeatureProfile>(contents)
            ?? throw new InvalidDataException("Legacy feature profile JSON was empty.");
        if (!AreAllKeepFeaturesValid(profile.KeepFeatures))
            throw new InvalidDataException("Legacy feature profile has invalid KeepFeatures.");

        string directory = Path.GetDirectoryName(destination)
            ?? throw new InvalidDataException("Feature profile destination has no directory.");
        Directory.CreateDirectory(directory);
        string staged = Path.Combine(directory,
            "." + Path.GetFileName(destination) + ".migration-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            AtomicFileService.WriteDurableTemp(staged, contents);
            // Never overwrite a profile created by another process.
            File.Move(staged, destination, overwrite: false);
            UserFeatureProfile persisted =
                JsonSerializer.Deserialize<UserFeatureProfile>(ReadBoundedProfileJson(destination))
                ?? throw new InvalidDataException("Migrated feature profile could not be read back.");
            if (persisted.KeepFeatures == null ||
                !persisted.KeepFeatures.SequenceEqual(profile.KeepFeatures, StringComparer.Ordinal) ||
                persisted.UpdatedUtc != profile.UpdatedUtc)
                throw new InvalidDataException("Migrated feature preferences differ from source.");

            // Delete only after validation and readback. A failure anywhere
            // above leaves the legacy data available for manual recovery.
            File.Delete(legacy);
            return true;
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch (IOException) { }
        }
    }

    private static void EnsureMigrated() =>
        EnsureMigratedFromPaths(LegacyFilePath, FilePath, log: true);

    // The isolated migration smoke exercises the SAME production exception
    // propagation without touching the real user's profile or logs.
    private static void EnsureMigratedFromPaths(
        string legacy, string destination, bool log)
    {
        try
        {
            if (MigrateLegacyProfile(legacy, destination) && log)
                LogService.Info("profile", "Validated user feature profile migrated to LocalAppData.");
        }
        catch (Exception ex)
        {
            if (log)
                LogService.Error("profile", "Feature profile migration failed; feature writes blocked", ex);
            throw new InvalidOperationException(
                "Starší uživatelské preference nelze bezpečně převést; automatické změny jsou zablokované.", ex);
        }
    }
}
