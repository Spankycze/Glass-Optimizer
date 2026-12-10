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
        return LoadPhase();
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
        return ReadBoundedProfileJsonPhase(path);
    }

    private static UserFeatureProfile ReadProfileFromPath(string path) =>
        ReadProfileFromPath(path, out _);

    private static UserFeatureProfile ReadProfileFromPath(
        string path, out bool stableInvalid)
    {
        return ReadProfileFromPathPhase(path, out stableInvalid);
    }
}
