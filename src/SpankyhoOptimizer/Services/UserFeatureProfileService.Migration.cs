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
        return RunMigrationSafetySmokePhase(root);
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