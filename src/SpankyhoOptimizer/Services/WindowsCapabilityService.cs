using System;
using System.Collections.Generic;

namespace SpankyhoOptimizer.Services;

public sealed record WindowsCapabilitySnapshot(int Build, string ReleaseBand,
    bool StandardCimv2, bool PsMMAgent, bool TaskSchedulerCom, bool ModernPowerApi,
    bool FutureBuild, IReadOnlyList<string> Missing);

public static class WindowsCapabilityService
{
    private static readonly object Gate = new();
    private static readonly TimeSpan UnverifiedRetryDelay = TimeSpan.FromSeconds(30);
    private static WindowsCapabilitySnapshot? Cache;
    private static bool CacheVerified;
    private static DateTime RetryUnverifiedAfterUtc;

    public static WindowsCapabilitySnapshot Current
    {
        get
        {
            lock (Gate)
            {
                // The native probe distinguishes "provider answered absent"
                // from "provider could not be asked" (null). Right after boot
                // WMI may still be starting; caching that unverified answer
                // for the process lifetime would permanently block memory
                // compression, audits and tweaks without any user recovery.
                // Fully verified snapshots stay cached forever as before.
                if (Cache != null && (CacheVerified || DateTime.UtcNow < RetryUnverifiedAfterUtc))
                    return Cache;
                Cache = Probe(out CacheVerified);
                RetryUnverifiedAfterUtc = CacheVerified
                    ? DateTime.MinValue
                    : DateTime.UtcNow.Add(UnverifiedRetryDelay);
                return Cache;
            }
        }
    }

    public static bool Supports(string capability) => capability.ToLowerInvariant() switch
    {
        "standardcimv2" => Current.StandardCimv2,
        "ps_mmagent" => Current.PsMMAgent,
        "taskscheduler" => Current.TaskSchedulerCom,
        "power" => Current.ModernPowerApi,
        _ => false
    };

    private static WindowsCapabilitySnapshot Probe(out bool fullyVerified)
    {
        int build = Environment.OSVersion.Version.Build;
        var missing = new List<string>();
        bool? standard = AskNamespace(@"root\StandardCimv2");
        bool? mma = AskNamespace(@"root\Microsoft\Windows\PS_MMAgent");
        bool? task = AskScheduleService();
        bool power = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
        if (standard != true) missing.Add("root\\StandardCimv2");
        if (mma != true) missing.Add("PS_MMAgent");
        if (task != true) missing.Add("Task Scheduler COM");
        if (!power) missing.Add("Modern power API");
        // Until every provider answered, treat the snapshot as transient.
        fullyVerified = standard.HasValue && mma.HasValue && task.HasValue;
        string band = build >= 26300 ? "26H2+" : build >= 26100 ? "24H2/25H2" : "Legacy Windows 11";
        return new WindowsCapabilitySnapshot(build, band, standard == true, mma == true,
            task == true, power, build >= 26300, missing);
    }

    private static bool? AskNamespace(string path)
    {
        try { return RustNativeCore.TryIsCimNamespaceAvailable(path); }
        catch (Exception) { return null; }
    }

    private static bool? AskScheduleService()
    {
        try { return Type.GetTypeFromProgID("Schedule.Service") != null; }
        catch (Exception) { return null; }
    }
}
