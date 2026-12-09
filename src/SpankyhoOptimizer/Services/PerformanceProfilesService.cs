using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{
    [GeneratedRegex(@"Ryzen\s+(?:7|9|5|3)\s+[789]\d{3}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Ryzen7000Or9000Regex();

    [GeneratedRegex(@"Ryzen\s+(?:7|9|5|3)\s+[35]\d{3}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Ryzen3000Or5000Regex();

    [GeneratedRegex(@"i[3579]-1[2-9]\d{3}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex IntelHybridRegex();

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex PowerPlanGuidRegex();

    [GeneratedRegex(@"AC Power Setting Index\s*:\s*(?<hex>0x[0-9a-fA-F]{1,8})", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex AcPowerSettingIndexRegex();

    [GeneratedRegex(@"^\s*(?<guid>[0-9a-fA-F-]{36})\s+(?<alias>[A-Za-z0-9_]+)\s*$", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex PowerAliasLineRegex();

    [GeneratedRegex(@"^\s*[^:\r\n]*\bGUID\b[^:\r\n]*:\s*(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((?<name>[^\r\n]+)\)\s*\*?\s*$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex PowerSchemeInventoryRowRegex();

    [GeneratedRegex(@"^/setacvalueindex\s+\S+\s+(?<group>\S+)\s+(?<setting>\S+)\s+(?<val>-?\d+)\s*$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex SetAcValueIndexArgsRegex();
    private static readonly char[] LineSeparators = { '\r', '\n' };
    private static readonly object NicCacheLock = new();
    private static string? _nicSummaryCache;
    private static DateTime _nicSummaryAt;
    private static IReadOnlyDictionary<string, string>? _nicCapabilityCache;
    private static DateTime _nicCapabilityAt;
    private static Task<IReadOnlyDictionary<string, string>>? _nicCapabilityInFlight;
    private static int _nicCapabilityGeneration;
    private static bool _nicCapabilityPersistentChecked;
    private const string NicCapabilityPersistentKey = "nic-capabilities-v1";
    private static readonly TimeSpan NicCapabilityPersistentTtl = TimeSpan.FromHours(6);
    private const string PowerSettingsRoot = @"SYSTEM\CurrentControlSet\Control\Power\PowerSettings";
    private const string PowerSchemesRoot = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    private const string CpuSubgroup = "54533251-82be-4824-96c1-47b60b740d00";
    private const string BoostMode = "be337238-0d82-4146-a960-4f3749d470c7";
    private const string Epp = "36687f9e-e3a5-4dbf-b1dc-15eb381c6863";
    private const string Cooling = "94d3a615-a899-4ac5-ae2b-e4d8f634367f";
    private const string PerfAutonomous = "8baa4a8a-14c6-4451-8e8b-14bdbd197537";
    private const string PerfIncPolicy = "465e1f50-b610-473a-ab58-00d1077dc418";
    private const string PerfDecPolicy = "40fbefc7-2e9d-4d25-a185-0cfd8574bac6";
    private const string PerfIncThreshold = "06cadf0e-64ed-448a-8927-ce7bf90eb35d";
    private const string PerfDecThreshold = "12a0ab44-fe28-4fa9-b3bd-4b64f44960a6";
    private const string PerfCheck = "4d2b0152-7d5c-498b-88e2-34345392a2c5";
    private const string CoreParkMin = "0cc5b647-c1df-4637-891a-dec35c318583";
    private const string CoreParkMax = "ea062031-0e34-4ff1-9b6d-eb1059334028";
    private const string CoreParkIncPolicy = "c7be0679-2817-4d69-9d02-519a537ed0c6";
    private const string CoreParkDecPolicy = "71021b41-c749-4d21-be74-a00f335d582b";
    private const string CoreParkIncTime = "2ddd5a84-5a71-437e-912a-db0b8c788732";
    private const string CoreParkDecTime = "dfd10d17-d5eb-45dd-877a-9a34ddd15c82";
    private const string LatencyHintUnpark = "616cdaa5-695e-4545-97ad-97dc2d1bdd88";
    private const string LatencyHintEpp = "4b70f900-cdd9-4e66-aa26-ae8417f98173";
    private const string LatencyHintPerf = "619b7505-003b-4e82-b7a6-4dd29c300971";
    private const string PerfDutyCycling = "4e4450b3-6179-4e91-b8f1-5bb9938f81a1";
    private const string IdleDisable = "5d76a2ca-e8c0-402f-a133-2158492d58ad";
    private const string AwayMode = "25dfa149-5dd1-4736-b5ab-e8a37b5b8187";
    private const string NvmePrimaryIdleTimeout = "d639518a-e56d-4345-8af2-b9f32fb26109";
    private const string NvmeSecondaryIdleTimeout = "d3d55efd-c1ff-424e-9dc3-441be7833010";
    private const string NvmePrimaryLatencyTolerance = "fc95af4d-40e7-4b6d-835a-56d131dbc80e";
    private const string NvmeSecondaryLatencyTolerance = "dbc9e238-6de9-49e3-92cd-8c2b4946b472";
    private const string NvmeNoppme = "fc7372b6-ab2d-43ee-8797-15e9841f2cca";
    private static readonly Lazy<string> CpuNameCache = new(() =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString")?.ToString() ?? Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Neznámý CPU").Trim();
    });
    private static readonly Lazy<string> CpuVendorCache = new(() =>
    {
        string cpu = CpuNameCache.Value;
        if (cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase) || cpu.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) || cpu.Contains("Core", StringComparison.OrdinalIgnoreCase)) return "Intel";
        return "Generic";
    });

    public sealed record AdaptivePowerProfile(
        string CpuName, string Vendor, string Architecture, bool Mobile, int LogicalProcessors,
        int Epp, int Boost, int CoreMin, int IncThreshold, int DecThreshold,
        int IncPolicy, int DecPolicy, int PerfCheckMs);
    public sealed record PowerProfileProgress(int Current, int Total, int Percent, string Stage, string Detail);

    public static AdaptivePowerProfile GetAdaptivePowerProfile()
    {
        string cpu = GetCpuName();
        string vendor = GetCpuVendor();
        bool mobile = IsLaptop();
        int logical = Math.Max(1, Environment.ProcessorCount);
        string arch = DetectCpuArchitecture(cpu, vendor);

        int epp;
        int coreMin;
        int incThreshold;
        int decThreshold;
        int perfCheck;

        if (mobile)
        {
            epp = 28; coreMin = 10; incThreshold = 25; decThreshold = 15; perfCheck = 20;
        }
        else if (arch is "AMD Ryzen 7000/9000")
        {
            epp = 12; coreMin = 100; incThreshold = 10; decThreshold = 8; perfCheck = 15;
        }
        else if (arch is "AMD Ryzen 3000/5000")
        {
            // Zen 2/3 (např. Ryzen 7 3700X, 2× CCX po 4 jádrech): 50 % coreMin drží
            // celý první CCX odparkovaný bez latence a nechává druhý CCX spát v C6
            // pro vyšší 1T PB2 boost (ve hrách jej rampa odparkuje na 100 %).
            // Vyšší prahy 20/12 % brání zbytečnému Rocket boostu na šum na pozadí.
            epp = 20; coreMin = 50; incThreshold = 20; decThreshold = 12; perfCheck = 15;
        }
        else if (arch == "Intel Hybrid")
        {
            epp = 12; coreMin = 100; incThreshold = 10; decThreshold = 8; perfCheck = 15;
        }
        else if (vendor == "AMD")
        {
            epp = 18; coreMin = 100; incThreshold = 12; decThreshold = 8; perfCheck = 15;
        }
        else if (vendor == "Intel")
        {
            epp = 15; coreMin = 100; incThreshold = 12; decThreshold = 8; perfCheck = 15;
        }
        else
        {
            epp = 20; coreMin = 100; incThreshold = 15; decThreshold = 10; perfCheck = 15;
        }

        return new(cpu, vendor, arch, mobile, logical, epp, 4, coreMin, incThreshold, decThreshold, 2, 1, perfCheck);
    }

    private static string DetectCpuArchitecture(string cpu, string vendor)
    {
        if (RustNativeCore.TryDetectCpuArchitecture(cpu, vendor, out string nativeArchitecture))
            return nativeArchitecture;
        if (vendor == "AMD")
        {
            if (Ryzen7000Or9000Regex().IsMatch(cpu) ||
                cpu.Contains("Ryzen 9 9", StringComparison.OrdinalIgnoreCase))
                return "AMD Ryzen 7000/9000";
            if (Ryzen3000Or5000Regex().IsMatch(cpu))
                return "AMD Ryzen 3000/5000";
            return "AMD";
        }

        if (vendor == "Intel")
        {
            if (cpu.Contains("Core Ultra", StringComparison.OrdinalIgnoreCase) ||
                IntelHybridRegex().IsMatch(cpu))
                return "Intel Hybrid";
            return "Intel";
        }
        return "Generic";
    }

    public static string GetCpuName() => CpuNameCache.Value;
    public static string GetCpuVendor() => CpuVendorCache.Value;
    public static bool IsLaptop() => NativeCore.HasSystemBattery();
}
