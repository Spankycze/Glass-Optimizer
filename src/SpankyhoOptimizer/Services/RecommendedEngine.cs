using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;
using ReasonCode = SpankyhoOptimizer.Services.RustNativeCore.RecommendedReason;
using TierCode = SpankyhoOptimizer.Services.RustNativeCore.RecommendedTier;

namespace SpankyhoOptimizer.Services;

public sealed record RecommendationDecision(
    string TweakId, bool Enable, bool Eligible, string Reason, string Tier);

public sealed record RecommendationPlan(
    DateTime CreatedUtc, string HardwareSummary,
    IReadOnlyList<RecommendationDecision> Decisions)
{
    public int EligibleCount => Decisions.Count(x => x.Eligible);
}

public static partial class RecommendedEngine
{
    private readonly record struct HardwareFlags(
        bool HasGpu,
        bool HasNetwork,
        bool HasStorage,
        bool IsLaptop,
        bool HasPrinter,
        bool HasBluetooth,
        bool HasCamera,
        bool HasTouch);

    internal static bool MustBlockRecommendations(SafePresetProfile preset) =>
        RustNativeCore.RecommendedProfileBlocked(preset.IsUntrusted, preset.ExcludedTweakIds);

    internal static bool MustBlockFeatureProfile(UserFeatureProfile profile) =>
        RustNativeCore.RecommendedProfileBlocked(profile.IsUntrusted, profile.KeepFeatures);

    internal static RecommendationPlan BuildBlockedFeatureProfilePlan(IEnumerable<TweakDefinition> tweaks)
    {
        const string reason = "Uložené používané funkce nejsou bezpečně čitelné. " +
                              "Recommended nemůže určit, co má chránit; změny jsou zablokované.";
        return new RecommendationPlan(DateTime.UtcNow,
            "Recommended blocked — used feature preferences unavailable",
            tweaks.Select(t => new RecommendationDecision(t.Id, t.Current, false, reason, "Blocked")).ToArray());
    }

    internal static RecommendationPlan BuildBlockedPresetPlan(IEnumerable<TweakDefinition> tweaks)
    {
        // Never infer permission to alter a tweak from missing/garbled user
        // exclusions. Preserve every current state without a hardware probe.
        const string reason = "Nelze bezpečně načíst uložené výjimky Recommended. " +
                              "Žádná změna nebude navržena, dokud se profil neopraví.";
        return new RecommendationPlan(DateTime.UtcNow,
            "Recommended blocked — saved exclusions unavailable",
            tweaks.Select(t => new RecommendationDecision(t.Id, t.Current, false, reason, "Blocked")).ToArray());
    }

    public static async Task<RecommendationPlan> BuildAsync(
        IEnumerable<TweakDefinition> tweaks, CancellationToken token = default)
    {
        var preset = SafePresetProfileService.Load();
        if (MustBlockRecommendations(preset))
            return BuildBlockedPresetPlan(tweaks);
        var features = UserFeatureProfileService.Load();
        if (MustBlockFeatureProfile(features))
            return BuildBlockedFeatureProfilePlan(tweaks);
        var keepFeatures = features.KeepFeatures.ToHashSet(StringComparer.OrdinalIgnoreCase);
        uint featureMask = RustNativeCore.RecommendedFeatureMask(keepFeatures);
        var excludedTweaks = preset.ExcludedTweakIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hw = await HardwareSnapshotService.GetAsync(false, token);
        var flags = new HardwareFlags(
            HasGpu: hw.Gpu != null && !string.IsNullOrWhiteSpace(hw.Overview.Gpu),
            HasNetwork: hw.HasClass("Net"),
            HasStorage: hw.HasClass("DiskDrive") || hw.HasClass("Disk") || hw.HasName("NVMe") || hw.HasName("SSD"),
            IsLaptop: hw.HasClass("Battery") || hw.HasName("Battery"),
            HasPrinter: hw.HasClass("Printer") || hw.HasClass("PrintQueue") || hw.HasName("Printer"),
            HasBluetooth: hw.HasClass("Bluetooth") || hw.HasName("Bluetooth"),
            HasCamera: hw.HasClass("Camera") || hw.HasClass("Image") || hw.HasName("Camera") || hw.HasName("Webcam") || hw.HasName("Scanner"),
            HasTouch: hw.HasName("Touch") || hw.HasName("Pen") || hw.HasName("Digitizer"));

        var list = new List<RecommendationDecision>();
        foreach (var t in tweaks)
        {
            token.ThrowIfCancellationRequested();
            list.Add(Evaluate(t, hw, flags, featureMask, excludedTweaks));
        }
        string summary = $"{hw.Overview.Cpu} • {hw.Overview.Gpu} • build {hw.WindowsBuild}";
        return new(DateTime.UtcNow, summary, list);
    }
    private static RecommendationDecision Evaluate(
        TweakDefinition t, HardwareSnapshot hw, HardwareFlags flags,
        uint keepFeatures, HashSet<string> excludedTweaks)
    {
        static byte Flag(bool value) => (byte)(value ? 1 : 0);

        // An unloaded tweak must never invoke the version matrix.
        bool loaded = t.IsLoaded;
        var version = loaded ? TweakVersionMatrixService.Check(t) : null;
        var input = new RustNativeCore.RecommendedInput
        {
            WindowsBuild = hw.WindowsBuild,
            KeepFeatures = keepFeatures,
            Loaded = Flag(loaded),
            Supported = Flag(version?.Supported == true),
            Tested = Flag(version?.Tested == true),
            Recommended = Flag(t.Recommended),
            Advanced = Flag(t.Risk == TweakRisk.Advanced),
            Excluded = Flag(excludedTweaks.Contains(t.Id)),
            HasGpu = Flag(flags.HasGpu),
            HasNetwork = Flag(flags.HasNetwork),
            HasStorage = Flag(flags.HasStorage),
            IsLaptop = Flag(flags.IsLaptop),
            HasPrinter = Flag(flags.HasPrinter),
            HasBluetooth = Flag(flags.HasBluetooth),
            HasCamera = Flag(flags.HasCamera),
            HasTouch = Flag(flags.HasTouch)
        };
        var result = RustNativeCore.EvaluateRecommended(input, t.Id?.ToLowerInvariant(), t.Group, t.Section);
        return EvaluatePhase(t, hw, version, result);
    }
}