using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    // Explicit UTF-16 lengths preserve embedded NUL and unpaired surrogates.
    [StructLayout(LayoutKind.Sequential)]
    private struct RecommendedText
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Value;
        public int Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RecommendedInput
    {
        public int WindowsBuild;
        public uint KeepFeatures;
        public byte Loaded, Supported, Tested, Recommended, Advanced, Excluded;
        public byte HasGpu, HasNetwork, HasStorage, IsLaptop;
        public byte HasPrinter, HasBluetooth, HasCamera, HasTouch;
    }

    internal enum RecommendedReason : uint
    {
        NotLoaded = 1, Unsupported = 2, Manual = 3, Excluded = 4,
        NoGpu = 5, HagsBuild = 6, NoStorage = 7, NoNetwork = 8, LaptopPower = 9,
        DetectedPrinter = 10, DetectedBluetooth = 11, DetectedCamera = 12,
        DetectedTouch = 13, DetectedBattery = 14, LaptopHeat = 15, BluetoothPresent = 16,
        MemoryCompression = 17, Hags = 18, Trim = 19, Network = 20,
        GeneralLaptop = 21, General = 22, VersionMessage = 23,
        UsedPrinter = 100, UsedBluetooth = 101, UsedXbox = 102, UsedBio = 103,
        UsedPhone = 104, UsedCamera = 105, UsedRdp = 106, UsedVpn = 107,
        UsedTouch = 108, UsedUpdates = 109, UsedStore = 110,
        UsedNotifications = 111, UsedHyperv = 112
    }

    internal enum RecommendedTier : uint
    {
        Blocked = 1, Manual = 2, Custom = 3, Protected = 4,
        AutoProtected = 5, Safe = 6, Revalidate = 7
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RecommendedResult
    {
        public RecommendedReason Reason;
        public RecommendedTier Tier;
        public uint Eligible;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_recommended_profile(byte untrusted,
        [In] RecommendedText[] entries, int count, out uint keepFeatures);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_recommended_evaluate([In] in RecommendedInput input,
        [MarshalAs(UnmanagedType.LPWStr)] string? id, int idLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? group, int groupLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? section, int sectionLength,
        out RecommendedResult output);

    private static RecommendedText[] MapRecommendedTexts(IReadOnlyCollection<string>? values)
    {
        if (values is null) return Array.Empty<RecommendedText>();
        var entries = new RecommendedText[values.Count];
        int index = 0;
        foreach (string? value in values)
            entries[index++] = new RecommendedText { Value = value, Length = value?.Length ?? -1 };
        return entries;
    }

    internal static bool RecommendedProfileBlocked(bool untrusted, string[]? values)
    {
        try
        {
            if (!IsAvailable || Version < RuntimePolicyAbi) return true;
            return spanky_recommended_profile((byte)(untrusted ? 1 : 0), MapRecommendedTexts(values),
                values?.Length ?? -1, out _) != 0;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return true;
        }
    }

    internal static uint RecommendedFeatureMask(HashSet<string> keepFeatures)
    {
        RequireRuntimePolicy();
        // The set is constructed with StringComparer.OrdinalIgnoreCase. Native
        // matches rule keys using the same UTF-16 ordinal semantics.
        int status = spanky_recommended_profile(0, MapRecommendedTexts(keepFeatures),
            keepFeatures.Count, out uint mask);
        if (status != 0 || (mask & ~0x1fffu) != 0)
            throw new InvalidOperationException("NativeCore rejected Recommended feature preferences; recommendations blocked.");
        return mask;
    }

    internal static RecommendedResult EvaluateRecommended(RecommendedInput input,
        string? loweredId, string? group, string? section)
    {
        RequireRuntimePolicy();
        // Deliberately no managed algorithm fallback: missing exports throw,
        // and malformed native results can never enable a recommendation.
        int status = spanky_recommended_evaluate(in input, loweredId, loweredId?.Length ?? -1,
            group, group?.Length ?? -1, section, section?.Length ?? -1, out var result);
        if (status != 1 || result.Eligible > 1 ||
            (result.Eligible == 1) != (result.Tier is RecommendedTier.Safe or RecommendedTier.Revalidate))
            throw new InvalidOperationException("NativeCore rejected Recommended evidence; recommendations blocked.");
        return result;
    }
}
