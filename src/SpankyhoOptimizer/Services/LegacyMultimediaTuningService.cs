using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record LegacyMultimediaSnapshot(
    string SystemResponsiveness,
    string NetworkThrottlingIndex,
    string GamesGpuPriority,
    string GamesPriority,
    string GamesSchedulingCategory,
    string GamesSfioPriority);

public static class LegacyMultimediaTuningService
{
    public static Task<LegacyMultimediaSnapshot> ReadAsync(CancellationToken token = default) =>
        Task.Run(ReadCore, token);

    private static LegacyMultimediaSnapshot ReadCore()
    {
        const string profilePath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        // Two keys, six values: one snapshot per key replaces six separate
        // lookups, and a key the core cannot read leaves the reader below in
        // charge rather than reporting its values as unset.
        IReadOnlyList<RustNativeCore.RegistryValueRow>? profileRows =
            RustNativeCore.TryReadRegistryKeyValues(
                RegistryHive.LocalMachine, RegistryView.Registry64, profilePath);
        IReadOnlyList<RustNativeCore.RegistryValueRow>? gamesRows =
            RustNativeCore.TryReadRegistryKeyValues(
                RegistryHive.LocalMachine, RegistryView.Registry64, profilePath + @"\Tasks\Games");
        if (profileRows is { } profile && gamesRows is { } games)
            return new LegacyMultimediaSnapshot(
                FormatDword(RustNativeCore.ValueOf(profile, "SystemResponsiveness")),
                FormatThrottle(RustNativeCore.ValueOf(profile, "NetworkThrottlingIndex")),
                FormatDword(RustNativeCore.ValueOf(games, "GPU Priority")),
                FormatDword(RustNativeCore.ValueOf(games, "Priority")),
                Convert.ToString(RustNativeCore.ValueOf(games, "Scheduling Category")) ?? "Not set",
                Convert.ToString(RustNativeCore.ValueOf(games, "SFIO Priority")) ?? "Not set");

        using var profileKey = Registry.LocalMachine.OpenSubKey(profilePath);
        using var gamesKey = Registry.LocalMachine.OpenSubKey(profilePath + @"\Tasks\Games");

        return new LegacyMultimediaSnapshot(
            FormatDword(profileKey?.GetValue("SystemResponsiveness")),
            FormatThrottle(profileKey?.GetValue("NetworkThrottlingIndex")),
            FormatDword(gamesKey?.GetValue("GPU Priority")),
            FormatDword(gamesKey?.GetValue("Priority")),
            Convert.ToString(gamesKey?.GetValue("Scheduling Category")) ?? "Not set",
            Convert.ToString(gamesKey?.GetValue("SFIO Priority")) ?? "Not set");
    }

    private static string FormatDword(object? value)
    {
        if (value == null) return "Not set / Windows default";
        try
        {
            uint raw = Convert.ToUInt32(value);
            return $"{raw} (0x{raw:X})";
        }
        catch
        {
            return Convert.ToString(value) ?? "Unknown";
        }
    }

    private static string FormatThrottle(object? value)
    {
        if (value == null) return "Not set / Windows default";
        try
        {
            uint raw = Convert.ToUInt32(value);
            return raw == uint.MaxValue
                ? "FFFFFFFF / throttling disabled"
                : $"{raw} (0x{raw:X})";
        }
        catch
        {
            return Convert.ToString(value) ?? "Unknown";
        }
    }
}
