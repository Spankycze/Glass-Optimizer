using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{
    private static void RequireWritableProfile(string path)
    {
        if (ReadProfileFromPath(path).IsUntrusted)
            throw new InvalidOperationException(
                "Uložené používané funkce nejsou čitelné; profil nebyl přepsán.");
    }

    // Serialize writes across GUI instances and RuntimeHosts. A single
    // background-app preference change must be merged with the CURRENT
    // profile, never with an earlier snapshot from another process.
    private static FileStream AcquireWriteLease()
    {
        Directory.CreateDirectory(StateRoot);
        try
        {
            return new FileStream(FilePath + ".lease", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                "Uživatelské preference právě ukládá jiná instance. Zkus změnu znovu.", ex);
        }
    }

    // Enforce the same 256 KiB contract BEFORE replacing a good profile.
    // A successful atomic write must always be readable by our bounded loader.
    private static void WriteValidatedProfileToPath(string path, UserFeatureProfile value)
    {
        string json = JsonSerializer.Serialize(value, IndentedJson);
        int byteCount = StrictProfileUtf8.GetByteCount(json);
        bool allowed = RustNativeCore.TryIsProfileByteSizeAllowed(byteCount, out bool nativeAllowed)
            ? nativeAllowed
            : byteCount <= MaxProfileBytes;
        if (!allowed)
            throw new InvalidOperationException(
                "Uživatelské preference překročily bezpečný limit 256 KiB; původní profil zůstal zachován.");
        AtomicFileService.WriteText(path, json);
    }

    private static UserFeatureProfile SaveUnderLease(IEnumerable<string> features)
    {
        string[] chosen = CanonicalizeFeatureKeys(features, nameof(features));

        // A formerly known current profile was deleted or became
        // unavailable. Do not migrate an older legacy copy or replace the
        // user's original choices with defaults during a Save.
        if (HadSavedProfile && !ProfileMetadata.Read().Exists)
            throw new InvalidOperationException(
                "Uložený profil už není dostupný. Změny nebyly přepsány.");
        EnsureMigrated();
        // Validate the actual physical file under the cross-process lease.
        // A native ID probe failure or independent external File.Replace is
        // not a verified state from which to overwrite another user's KEEP.
        FileMetadataStamp before = ProfileMetadata.Read();
        UserFeatureProfile current = ReadProfileFromPath(FilePath);
        FileMetadataStamp after = ProfileMetadata.Read();
        if (!HasVerifiedEditSnapshot(current, before, after, HadSavedProfile))
            throw new InvalidOperationException(
                "Uložené uživatelské preference nelze bezpečně ověřit; změna nebyla provedena.");

        var value = new UserFeatureProfile(chosen, DateTime.UtcNow);
        WriteValidatedProfileToPath(FilePath, value);

        UserFeatureProfile persisted = ReadProfileFromPath(FilePath);
        if (persisted.IsUntrusted ||
            !persisted.KeepFeatures.SequenceEqual(value.KeepFeatures,
                StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Feature profile read-back nepotvrdil uložené preference.");

        Cache = persisted;
        CacheStamp = ProfileMetadata.Read();
        CacheStableInvalid = false;
        HadSavedProfile = true;
        return persisted;
    }

    public static void Save(IEnumerable<string> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        lock (Gate)
        {
            using FileStream lease = AcquireWriteLease();
            _ = SaveUnderLease(features);
        }
    }

    // Used for per-app Keep/Unused/Default edits: take the shared lease
    // BEFORE loading the profile, then change only that one preference.
    // Multiple GUI instances therefore cannot accidentally replace each
    // other's unrelated user choices.
    public static UserFeatureProfile Update(Func<UserFeatureProfile, string[]> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (Gate)
        {
            using FileStream lease = AcquireWriteLease();
            // Do not use Load()'s metadata-keyed cache for an edit. Another
            // GUI could atomically replace a same-length JSON profile during
            // the same file timestamp resolution and the cache would miss it.
            // The lease is held before reading, merging and writing.
            FileMetadataStamp before = ProfileMetadata.Read();
            if (HadSavedProfile && !before.Exists)
                throw new InvalidOperationException(
                    "Uložený profil už není dostupný. Změna nebyla provedena.");
            EnsureMigrated();
            before = ProfileMetadata.Read();
            UserFeatureProfile current = ReadProfileFromPath(FilePath);
            FileMetadataStamp after = ProfileMetadata.Read();
            if (!HasVerifiedEditSnapshot(current, before, after, HadSavedProfile))
                throw new InvalidOperationException(
                    "Aktuální uživatelské preference nejsou spolehlivě čitelné. Změna byla zablokována.");
            // Updated cache is only an optimization for subsequent display/
            // RuntimeHost reads; the edit itself always used disk evidence.
            Cache = current;
            CacheStamp = after;
            if (after.Exists) HadSavedProfile = true;
            string[] proposed = change(current)
                ?? throw new InvalidOperationException("Změna preferencí vrátila prázdný výsledek.");
            string[] canonical = CanonicalizeFeatureKeys(proposed, nameof(change));
            if (canonical.AsSpan().SequenceEqual(current.KeepFeatures))
                return current;
            return SaveUnderLease(canonical);
        }
    }
}
