using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public sealed record UserFeatureProfile(string[] KeepFeatures, DateTime UpdatedUtc)
{
    // Runtime-only state: never saved as part of user preferences.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUntrusted { get; init; }

    public bool Keeps(string key) =>
        RustNativeCore.TryUserProfileKeeps(IsUntrusted, KeepFeatures, key, out bool keeps)
            ? keeps
            : !IsUntrusted && KeepFeatures != null &&
              KeepFeatures.Contains(key, StringComparer.OrdinalIgnoreCase);
}
public static partial class UserFeatureProfileService
{
    private static string StateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer", "State");
    private static string FilePath => Path.Combine(StateRoot, "user-feature-profile.json");
    private static string LegacyFilePath => Path.Combine(LogService.Root, "user-feature-profile.json");
    private static readonly string[] Defaults = { "updates", "notifications", "store" };
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private const int MaxProfileBytes = 262144;
    private static readonly UTF8Encoding StrictProfileUtf8 = new(false, true);
    // A GUI/RuntimeHost reader must not block a second instance's atomic
    // File.Replace of KEEP choices. Allow deletion/rename, not in-place writes.
    private const FileShare ProfileReadShare = FileShare.Read | FileShare.Delete;
    private static readonly object Gate = new();
    private static readonly ReusableFileMetadata ProfileMetadata =
        new(FilePath, trackFileIdentity: true);
    private static UserFeatureProfile? Cache;
    private static FileMetadataStamp CacheStamp;
    private static bool CacheStableInvalid;
    private static bool HadSavedProfile;

    // Only deterministic invalid data may be cached as untrusted. A sharing
    // violation / transient I/O error must retry even with identical metadata.
    private static bool HasVerifiableProfileIdentity(FileMetadataStamp stamp) =>
        RustNativeCore.TryHasVerifiableProfileIdentity(stamp, out bool verifiable)
            ? verifiable
            : !stamp.Exists || stamp.FileIdentity != 0;

    // A cross-process write lease serializes OUR writers, not arbitrary
    // external file replacement. Never commit a user KEEP edit if an
    // existing physical file identity is unknown or changed during reading.
    private static bool HasVerifiedEditSnapshot(
        UserFeatureProfile profile, FileMetadataStamp before,
        FileMetadataStamp after, bool previouslySaved) =>
        RustNativeCore.TryHasVerifiedProfileEditSnapshot(
            profile.IsUntrusted, before, after, previouslySaved, out bool verified)
            ? verified
            : !profile.IsUntrusted && before == after &&
              HasVerifiableProfileIdentity(before) &&
              HasVerifiableProfileIdentity(after) &&
              (!previouslySaved || after.Exists);

    private static bool CanReuseProfileCache(UserFeatureProfile? cached,
        FileMetadataStamp observed, FileMetadataStamp saved, bool stableInvalid) =>
        RustNativeCore.TryCanReuseUserProfileCache(
            cached != null, cached?.IsUntrusted ?? false, observed, saved, stableInvalid, out bool reusable)
            ? reusable
            : cached != null && HasVerifiableProfileIdentity(observed) &&
              observed == saved && (!cached.IsUntrusted || stableInvalid);

    private static bool AreAllKeepFeaturesValid(string[]? keys)
    {
        if (keys == null) return false;
        foreach (string key in keys)
        {
            bool valid = RustNativeCore.TryValidateUserProfileKey(key, out bool nativeValid)
                ? nativeValid
                : !string.IsNullOrWhiteSpace(key);
            if (!valid) return false;
        }
        return true;
    }

    private static string[] CanonicalizeFeatureKeys(
        IEnumerable<string> features,
        string paramName)
    {
        string[] materialized = features as string[] ?? features.ToArray();
        if (RustNativeCore.TryCanonicalizeUserProfileKeys(
                materialized, out string[] canonical, out bool hasInvalidKey))
        {
            if (hasInvalidKey)
                throw new ArgumentException("Ukládaný profil obsahuje neplatný klíč.", paramName);
            return canonical;
        }

        string[] chosen = materialized.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        if (chosen.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Ukládaný profil obsahuje neplatný klíč.", paramName);
        return chosen;
    }

    public static UserFeatureProfile Load()
    {
        lock (Gate)
        {
            // The UI and RuntimeHost are separate processes. A permanently
            // cached trusted profile would miss a freshly saved KEEP choice
            // until restart. FileInfo.Refresh detects atomic replacements
            // without a watcher, timer or full JSON parse on every tick.
            FileMetadataStamp stamp = ProfileMetadata.Read();
            // A failed native file-ID probe cannot establish that an external
            // KEEP update was not missed. Deny until a later healthy read.
            if (!HasVerifiableProfileIdentity(stamp))
            {
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            if (CanReuseProfileCache(Cache, stamp, CacheStamp, CacheStableInvalid))
                return Cache!;

            // Check disappearance BEFORE legacy migration. Otherwise an old
            // legacy JSON could silently replace a recently deleted current
            // profile and resurrect stale KEEP choices as trusted state.
            if (!stamp.Exists && HadSavedProfile)
            {
                CacheStamp = stamp;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            try { EnsureMigrated(); }
            catch (InvalidOperationException)
            {
                // A broken legacy profile is NOT equivalent to an unused
                // first-run computer. Keep original data and deny writes.
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            stamp = ProfileMetadata.Read();
            if (stamp.Exists) HadSavedProfile = true;
            if (!HasVerifiableProfileIdentity(stamp))
            {
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }

            UserFeatureProfile fresh = ReadProfileFromPath(FilePath, out bool stableInvalid);
            FileMetadataStamp afterRead = ProfileMetadata.Read();
            if (!HasVerifiableProfileIdentity(afterRead) ||
                stamp != afterRead)
            {
                // The other process replaced the file DURING our read.
                // Retry on the next tick rather than caching mixed evidence.
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            CacheStamp = stamp;
            CacheStableInvalid = stableInvalid;
            return Cache = fresh;
        }
    }

    private static UserFeatureProfile UntrustedProfile() =>
        new(Array.Empty<string>(), DateTime.UtcNow) { IsUntrusted = true };
    // Isolated parser permits testing corrupt and sharing-locked profiles
    // without reading or modifying the user's actual LocalAppData.
    // A user-profile file is a handful of feature keys, never an unbounded
    // document. Read at most the actual 256 KiB of bytes, even if another
    // writer appends after the initial length check. Reject invalid UTF-8
    // without replacing characters in KEEP/UNUSED preference identities.
    private static string ReadBoundedProfileJson(string path)
    {
        using var stream = new FileStream(path, FileMode.Open,
            FileAccess.Read, ProfileReadShare);
        bool lengthAllowed = RustNativeCore.TryIsProfileByteSizeAllowed(stream.Length, out bool nativeAllowed)
            ? nativeAllowed
            : stream.Length <= MaxProfileBytes;
        if (!lengthAllowed)
            throw new InvalidDataException("Feature profile exceeds safe byte limit.");
        using var content = new MemoryStream((int)stream.Length);
        byte[] buffer = new byte[4096];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            long nextLength = content.Length + read;
            bool nextAllowed = RustNativeCore.TryIsProfileByteSizeAllowed(nextLength, out bool nativeNextAllowed)
                ? nativeNextAllowed
                : nextLength <= MaxProfileBytes;
            if (!nextAllowed)
                throw new InvalidDataException("Feature profile grew beyond safe byte limit.");
            content.Write(buffer, 0, read);
        }
        ReadOnlySpan<byte> raw = content.GetBuffer().AsSpan(0, (int)content.Length);
        if (RustNativeCore.TryValidateRawProfileUtf8(raw, out int statusCode, out int bomOffset))
        {
            if (statusCode == RustNativeCore.ProfileRawTooLarge)
                throw new InvalidDataException("Feature profile exceeds safe byte limit.");
            if (statusCode == RustNativeCore.ProfileRawInvalidUtf8)
                throw new DecoderFallbackException("Feature profile contains invalid UTF-8 bytes.");
            return StrictProfileUtf8.GetString(raw.Slice(bomOffset));
        }
        string json = StrictProfileUtf8.GetString(
            content.GetBuffer(), 0, (int)content.Length);
        return json.Length != 0 && json[0] == '\uFEFF' ? json[1..] : json;
    }

    private static UserFeatureProfile ReadProfileFromPath(string path) =>
        ReadProfileFromPath(path, out _);

    private static UserFeatureProfile ReadProfileFromPath(
        string path, out bool stableInvalid)
    {
        stableInvalid = false;
        try
        {
            // File.Exists reports false even for some access-denied failures.
            // Only a genuinely missing file means first-run defaults.
            var parsed = JsonSerializer.Deserialize<UserFeatureProfile>(ReadBoundedProfileJson(path))
                ?? throw new InvalidDataException("Saved feature profile was JSON null.");
            if (!AreAllKeepFeaturesValid(parsed.KeepFeatures))
                throw new InvalidDataException("Saved feature profile has missing/invalid KeepFeatures.");
            return parsed;
        }
        catch (FileNotFoundException) { return new(Defaults, DateTime.UtcNow); }
        catch (DirectoryNotFoundException) { return new(Defaults, DateTime.UtcNow); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException
                                   or DecoderFallbackException or UnauthorizedAccessException
                                   or System.Security.SecurityException)
        {
            int failureKind = ex switch
            {
                JsonException => RustNativeCore.ProfileFailureJson,
                InvalidDataException => RustNativeCore.ProfileFailureInvalidData,
                DecoderFallbackException => RustNativeCore.ProfileFailureInvalidUtf8,
                _ => RustNativeCore.ProfileFailureTransientIo
            };
            if (RustNativeCore.TryClassifyProfileReadFailure(
                    failureKind, out _, out _, out bool nativeStableInvalid))
                stableInvalid = nativeStableInvalid;
            else
                stableInvalid = ex is JsonException or InvalidDataException or DecoderFallbackException;
            LogService.Error("profile", "Saved feature preferences unavailable; Recommended and writes blocked", ex);
            // Never turn lost user protections into trusted defaults.
            return new UserFeatureProfile(Array.Empty<string>(), DateTime.UtcNow)
            {
                IsUntrusted = true
            };
        }
    }
}
