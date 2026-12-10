using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    private static UserFeatureProfile ReadProfileFromPathPhase(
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

