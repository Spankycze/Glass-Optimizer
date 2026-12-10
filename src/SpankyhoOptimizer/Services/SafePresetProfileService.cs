using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed record SafePresetProfile(
    string[] ExcludedTweakIds,
    DateTime UpdatedUtc)
{
    // Runtime-only safety status: never write it into a user's JSON file.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsUntrusted { get; init; }

    public bool Allows(string tweakId)
    {
        if (RustNativeCore.TrySafePresetAllows(IsUntrusted, ExcludedTweakIds, tweakId, out bool nativeAllowed))
            return nativeAllowed;
        return !IsUntrusted && ExcludedTweakIds != null &&
            !ExcludedTweakIds.Contains(tweakId, StringComparer.OrdinalIgnoreCase);
    }
}

public static partial class SafePresetProfileService
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private static string FilePath =>
        Path.Combine(LogService.Root, "safe-preset-profile.json");
    private static readonly object Gate = new();

    // Profile parsing isolated from the real settings location for safe testing.
    private static SafePresetProfile ReadProfileFromPath(string path)
    {
        try
        {
            // Read directly: File.Exists can return false on access-denied
            // paths, which is NOT the same as a missing first-run profile.
            var parsed = JsonSerializer.Deserialize<SafePresetProfile>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Safe preset was JSON null.");
            if (parsed.ExcludedTweakIds == null)
                throw new InvalidDataException("Safe preset contains invalid exclusion IDs.");
            bool exclusionsValid = RustNativeCore.TrySafePresetValidateExclusions(
                parsed.ExcludedTweakIds, out bool nativeValid)
                ? nativeValid
                : !parsed.ExcludedTweakIds.Any(string.IsNullOrWhiteSpace);
            if (!exclusionsValid)
                throw new InvalidDataException("Safe preset contains invalid exclusion IDs.");
            return parsed;
        }
        catch (FileNotFoundException) { return new(Array.Empty<string>(), DateTime.UtcNow); }
        catch (DirectoryNotFoundException) { return new(Array.Empty<string>(), DateTime.UtcNow); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException
                                   or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LogService.Error("safe-preset", "Saved exclusions unavailable: Recommended will not apply changes", ex);
            // Do not lose any explicitly excluded tweak if the saved profile
            // cannot be trusted. Keep the original file intact for recovery.
            return new SafePresetProfile(Array.Empty<string>(), DateTime.UtcNow)
            {
                IsUntrusted = true
            };
        }
    }

    internal static string RunFailClosedPresetSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-safe-preset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return RunFailClosedPresetSmokePhase(root);
    }

    public static SafePresetProfile Load()
    {
        lock (Gate)
        {
            // Recommendations must use the current exclusions, including edits
            // by another process and corruption after an earlier valid read.
            // This small profile is read once per recommendation plan, not per tweak.
            return ReadProfileFromPath(FilePath);
        }
    }
    public static void Save(IEnumerable<string> excludedTweakIds)
    {
        var rawItems = excludedTweakIds as IReadOnlyList<string> ?? excludedTweakIds.ToArray();
        string[] normalized = RustNativeCore.TrySafePresetNormalizeExclusions(
            rawItems, out string[] nativeNormalized)
            ? nativeNormalized
            : rawItems.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        var value = new SafePresetProfile(normalized, DateTime.UtcNow);
        lock (Gate)
        {
            Directory.CreateDirectory(LogService.Root);
            AtomicFileService.WriteText(FilePath,
                JsonSerializer.Serialize(value, IndentedJson));
        }
    }

}