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

public static class RecommendedEngine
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
        string reason = result.Reason switch
        {
            ReasonCode.NotLoaded => "Tweak není na tomto systému načtený nebo podporovaný.",
            ReasonCode.Unsupported or ReasonCode.VersionMessage => version!.Message,
            ReasonCode.Manual => "Není součástí bezpečného Recommended profilu.",
            ReasonCode.Excluded => "Vyloučeno uživatelem v bezpečném preset editoru.",
            ReasonCode.NoGpu => "Nebyla nalezena podporovaná GPU.",
            ReasonCode.HagsBuild => "HAGS vyžaduje modernější Windows build.",
            ReasonCode.NoStorage => "Nebyl nalezen SSD/NVMe/diskový device pro bezpečný TRIM profil.",
            ReasonCode.NoNetwork => "Nebyl nalezen aktivní síťový adaptér.",
            ReasonCode.LaptopPower => "Na notebooku se změna napájení neaplikuje automaticky.",
            ReasonCode.DetectedPrinter => "Auto-protected: detected printer.",
            ReasonCode.DetectedBluetooth => "Auto-protected: detected Bluetooth hardware.",
            ReasonCode.DetectedCamera => "Auto-protected: detected camera/scanner.",
            ReasonCode.DetectedTouch => "Auto-protected: detected touch/pen device.",
            ReasonCode.DetectedBattery => "Auto-protected: detected battery/mobile platform.",
            ReasonCode.LaptopHeat => "Na notebooku může zvýšit spotřebu a teploty.",
            ReasonCode.BluetoothPresent => "Bluetooth hardware je přítomný.",
            ReasonCode.MemoryCompression => $"Memory Compression je doporučená pro detekovanou RAM: {hw.Overview.Ram}.",
            ReasonCode.Hags => $"HAGS je dostupný pro {hw.Overview.Gpu} na buildu {hw.WindowsBuild}.",
            ReasonCode.Trim => "TRIM je doporučený pro detekované moderní úložiště; read-back se ověří po změně.",
            ReasonCode.Network => "Aktivní síťový adaptér byl detekován; použije se pouze podporovaný read-back stav.",
            ReasonCode.GeneralLaptop => "Bezpečný Recommended kandidát; notebookové napájení je chráněné.",
            ReasonCode.General => "Bezpečný Recommended kandidát pro tento hardware.",
            ReasonCode.UsedPrinter => "Chrání používanou funkci: tisk.",
            ReasonCode.UsedBluetooth => "Chrání používanou funkci: Bluetooth.",
            ReasonCode.UsedXbox => "Chrání používanou funkci: Xbox / Game Pass.",
            ReasonCode.UsedBio => "Chrání používanou funkci: Windows Hello.",
            ReasonCode.UsedPhone => "Chrání používanou funkci: Phone Link.",
            ReasonCode.UsedCamera => "Chrání používanou funkci: kamera/skener.",
            ReasonCode.UsedRdp => "Chrání používanou funkci: Remote Desktop.",
            ReasonCode.UsedVpn => "Chrání používanou funkci: VPN.",
            ReasonCode.UsedTouch => "Chrání používanou funkci: dotyk/pero.",
            ReasonCode.UsedUpdates => "Chrání používanou funkci: aktualizace.",
            ReasonCode.UsedStore => "Chrání používanou funkci: Microsoft Store.",
            ReasonCode.UsedNotifications => "Chrání používanou funkci: oznámení.",
            ReasonCode.UsedHyperv => "Chrání používanou funkci: Hyper-V/WSL2.",
            _ => throw new InvalidOperationException("NativeCore returned an unknown Recommended reason; recommendations blocked.")
        };
        string tier = result.Tier switch
        {
            TierCode.Blocked => "Blocked",
            TierCode.Manual => "Manual",
            TierCode.Custom => "Custom",
            TierCode.Protected => "Protected",
            TierCode.AutoProtected => "AutoProtected",
            TierCode.Safe => "Safe",
            TierCode.Revalidate => "Revalidate",
            _ => throw new InvalidOperationException("NativeCore returned an unknown Recommended tier; recommendations blocked.")
        };
        bool eligible = result.Eligible == 1;
        return new(t.Id, eligible || t.Current, eligible, reason, tier);
    }
}
