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

    public static Task<string> ApplyPerformancePowerProfileAsync(CancellationToken token = default)
        => ApplyPerformancePowerProfileAsync(null, token);

    public static async Task<string> ApplyPerformancePowerProfileAsync(IProgress<PowerProfileProgress>? progress, CancellationToken token = default)
    {
        return await OperationCoordinator.RunExclusiveAsync("performance-power", async ct =>
        {
            var adaptive = GetAdaptivePowerProfile();
            const int totalSteps = 45;
            int progressStep = 0;
            void Report(string stage, string detail, int? percent = null)
            {
                int pct = percent ?? Math.Clamp((int)Math.Round(progressStep * 100d / totalSteps), 0, 100);
                progress?.Report(new PowerProfileProgress(progressStep, totalSteps, pct, stage, detail));
            }
            Report("Příprava", "Načítám aktivní power plán…", 1);
            string vendor = adaptive.Vendor;
            string cpu = adaptive.CpuName;
            bool mobile = adaptive.Mobile;
            int epp = adaptive.Epp;
            int boost = adaptive.Boost;
            string? originalGuid = null;
            string? newGuid = null;
            bool createdNew = false;
            bool guardCommitted = false;
            var duplicateGuids = new List<string>();
            var rollbackValues = new List<(string Subgroup, string Setting, int Original)>();
            try
            {
                // One PowerEnumerate pass sees the same complete inventory as the
                // two tool reads and cannot come back truncated or localized in a
                // way that hides the active scheme. An older native core or an
                // ambiguous answer keeps the fail-closed tool preflight.
                PerformanceApplyPreflight? preflightNative = TryBuildPerformanceApplyPreflightNative();
                PerformanceApplyPreflight preflight;
                if (preflightNative != null)
                {
                    preflight = preflightNative;
                }
                else
                {
                    var active = await ProcessRunner.RunAsync(
                        "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct)
                        .ConfigureAwait(false);
                    // Read-only preflight MUST establish the real active scheme
                    // before creating or mutating a performance power plan.
                    if (!active.Success)
                        throw new InvalidOperationException(
                            "Nelze zjistit původní aktivní plán; aplikace profilu byla zablokována.");
                    var planList = await ProcessRunner.RunAsync(
                        "powercfg.exe", "/list", TimeSpan.FromSeconds(15), ct)
                        .ConfigureAwait(false);
                    preflight = BuildPerformanceApplyPreflight(
                        active.Success, active.StdOut + active.StdErr,
                        planList.Success, planList.StdOut + "\n" + planList.StdErr);
                }
                originalGuid = preflight.ActiveGuid;
                duplicateGuids.AddRange(preflight.ReusableGuids);
                newGuid = duplicateGuids.FirstOrDefault(g => string.Equals(g, originalGuid, StringComparison.OrdinalIgnoreCase)) ?? duplicateGuids.FirstOrDefault();
                // The alias map is needed before the plan is created: it turns
                // SCHEME_BALANCED into the GUID PowerDuplicateScheme expects.
                var powerAliases = await ReadPowerAliasesAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(newGuid))
                {
                    if (TryDuplicateBalancedSchemeNative(powerAliases, out string duplicatedGuid))
                    {
                        newGuid = duplicatedGuid;
                    }
                    else
                    {
                        var duplicate = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/duplicatescheme SCHEME_BALANCED", TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
                        newGuid = PowerPlanGuidRegex().Match(duplicate.StdOut + duplicate.StdErr).Value;
                        if (!duplicate.Success)
                            throw new InvalidOperationException(
                                "powercfg nepotvrdil vytvoření platného výkonového plánu.");
                    }
                    if (!Guid.TryParse(newGuid, out Guid createdGuid) ||
                        createdGuid == Guid.Empty)
                        throw new InvalidOperationException(
                            "powercfg nepotvrdil vytvoření platného výkonového plánu.");
                    createdNew = true;
                    await RequirePowerCfgAsync($"/changename {newGuid} \"Spankyho Performance\"", ct);
                }
                var settings = new (string Args, string Label, string Target)[]
                {
                    ($"/setacvalueindex {newGuid} SUB_PROCESSOR PROCTHROTTLEMIN 5", "CPU minimum", "5 %"),
                    ($"/setacvalueindex {newGuid} SUB_PROCESSOR PROCTHROTTLEMAX 100", "CPU maximum", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {BoostMode} {boost}", "Boost mode", "Efficient Aggressive"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {Epp} {epp}", "Energy Performance Preference", $"EPP {epp}"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {Cooling} 1", "System cooling policy", "Active"),
                    ($"/setacvalueindex {newGuid} SUB_PCIEXPRESS ASPM 0", "PCI Express ASPM", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK DISKIDLE 0", "Disk idle timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmePrimaryIdleTimeout} 0", "Primary NVMe Idle Timeout", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeSecondaryIdleTimeout} 0", "Secondary NVMe Idle Timeout", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmePrimaryLatencyTolerance} 0", "Primary NVMe APST latency", "0 ms"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeSecondaryLatencyTolerance} 0", "Secondary NVMe APST latency", "0 ms"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeNoppme} 0", "NVMe NOPPME", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_VIDEO VIDEOIDLE 0", "Display idle timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP STANDBYIDLE 0", "Sleep timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP HIBERNATEIDLE 0", "Hibernate timeout", "Never"),
                    ($"/setacvalueindex {newGuid} 2a737441-1930-4402-8d77-b2bebba308a3 0853a681-27c8-4100-a2fd-82013e970683 {(mobile ? 1 : 0)}", "USB selective suspend", mobile ? "Windows default" : "Off"),
                    ($"/setacvalueindex {newGuid} 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0", "Wi-Fi power saving", "Maximum Performance"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfAutonomous} 1", "CPPC autonomous mode", "Enabled"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfIncPolicy} {adaptive.IncPolicy}", "Performance increase policy", "Rocket"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDecPolicy} {adaptive.DecPolicy}", "Performance decrease policy", "Single"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfIncThreshold} {adaptive.IncThreshold}", "Increase threshold", $"{adaptive.IncThreshold} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDecThreshold} {adaptive.DecThreshold}", "Decrease threshold", $"{adaptive.DecThreshold} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfCheck} {adaptive.PerfCheckMs}", "Performance check interval", $"{adaptive.PerfCheckMs} ms"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkMin} {adaptive.CoreMin}", "Core Parking minimum", $"{adaptive.CoreMin} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkMax} 100", "Core Parking maximum", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkIncPolicy} 2", "Core Parking increase policy", "Fast"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkDecPolicy} 0", "Core Parking decrease policy", "Ideal"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkIncTime} 1", "Core Parking increase time", "1 interval"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkDecTime} 10", "Core Parking decrease time", "10 intervals"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintUnpark} 100", "Latency hint unpark", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintEpp} 10", "Latency hint EPP", "10"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintPerf} 100", "Latency hint performance", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDutyCycling} 0", "Processor duty cycling", "Disabled"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {IdleDisable} 0", "CPU idle states", "Enabled"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP RTCWAKE 2", "Wake timers", "Important only"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP HYBRIDSLEEP 0", "Hybrid Sleep", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP AWAYMODE 0", "Away Mode", "Off"),
                    ($"/setacvalueindex {newGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 10778347-1370-4ee0-8bbd-33bdacaade49 1", "Video playback bias", "Performance"),
                    ($"/setacvalueindex {newGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 0", "Video quality bias", "Optimize Quality")
                };
                int changedSettings = 0;
                int nativeWrites = 0;
                int unchangedSettings = 0;
                int unsupportedSettings = 0;
                // Every setting of this pass probes the same two key paths, so each is
                // walked from HKLM once and the leaves open relatively from the handle.
                using RegistryKey? powerSettings =
                    Registry.LocalMachine.OpenSubKey(PowerSettingsRoot);
                using RegistryKey? appliedScheme =
                    Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{newGuid}");
                for (int i = 0; i < settings.Length; i++)
                {
                    var item = settings[i];
                    progressStep = 3 + i;
                    int pct = 6 + (int)Math.Round((i + 1) * 68d / settings.Length);

                    bool writtenNatively = false;
                    if (TryParseSetAcValueArgs(item.Args, out string subgroup, out string setting, out int desired))
                    {
                        if (!IsPowerSettingSupported(subgroup, setting, powerAliases, powerSettings))
                        {
                            unsupportedSettings++;
                            Report("Přeskočeno", $"{item.Label} není na tomto systému podporováno", pct);
                            continue;
                        }

                        int? originalValue = null;
                        if (TryReadPlanAcValueFromRegistry(subgroup, setting, powerAliases, appliedScheme, out int current))
                        {
                            originalValue = current;
                            if (current == desired)
                            {
                                unchangedSettings++;
                                Report("Kontrola", $"{item.Label} už odpovídá", pct);
                                continue;
                            }
                        }

                        if (!createdNew)
                        {
                            if (originalValue is null)
                            {
                                if (!Guid.TryParse(newGuid, out Guid schemeGuid) ||
                                    !TryReadPlanAcValueNative(schemeGuid, subgroup, setting, powerAliases, out int nativeCurrent))
                                    throw new InvalidOperationException(
                                        $"Nelze získat původní hodnotu {item.Label}; zápis byl zablokován.");
                                originalValue = nativeCurrent;
                            }

                            string rollbackSubgroup = ResolvePowerToken(subgroup, powerAliases);
                            string rollbackSetting = ResolvePowerToken(setting, powerAliases);
                            if (!Guid.TryParse(rollbackSubgroup, out _) ||
                                !Guid.TryParse(rollbackSetting, out _))
                                throw new InvalidOperationException(
                                    $"Nelze jednoznačně určit původní nastavení {item.Label}; zápis byl zablokován.");
                            rollbackValues.Add((rollbackSubgroup, rollbackSetting, originalValue.Value));
                        }

                        writtenNatively = TryWritePlanAcValueNative(
                            newGuid, subgroup, setting, desired, powerAliases);
                    }

                    Report("Aplikuji", $"{item.Label} → {item.Target}", pct);
                    if (writtenNatively) nativeWrites++;
                    else await RequirePowerCfgAsync(item.Args, ct);
                    changedSettings++;
                }
                LogService.Info("performance", $"POWER_SELECTIVE_APPLY changed={changedSettings} unchanged={unchangedSettings} unsupported={unsupportedSettings} native={nativeWrites} total={settings.Length}");
                progressStep = 42; Report("Aktivace", "Aktivuji Spankyho Performance…", 76);
                if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(newGuid)))
                    await RequirePowerCfgAsync($"/setactive {newGuid}", ct);
                // The activation is PowerSetActiveScheme, so the confirmation is the
                // matching PowerGetActiveScheme. A genuine mismatch still throws; only
                // a core that cannot answer falls back to the tool read.
                if (!await WaitForAppliedPowerSchemeReadbackNativeAsync(newGuid, ct).ConfigureAwait(false))
                {
                    var verifyActive = await ProcessRunner.RunAsync("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    EnsureAppliedPowerSchemeReadback(
                        newGuid, verifyActive.Success, verifyActive.StdOut + verifyActive.StdErr);
                }
                progressStep = 43; Report("Ověření", "Aktivní plán potvrzen. Paralelně ověřuji CPU, sleep a latency hodnoty…", 82);
                var verifyItems = new (string Subgroup, string Setting, int Expected)[]
                {
                    ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 5),
                    ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100),
                    (CpuSubgroup, BoostMode, boost),
                    (CpuSubgroup, Epp, epp),
                    (CpuSubgroup, Cooling, 1),
                    ("SUB_PCIEXPRESS", "ASPM", 0),
                    ("SUB_DISK", "DISKIDLE", 0),
                    ("SUB_DISK", NvmePrimaryIdleTimeout, 0),
                    ("SUB_DISK", NvmeSecondaryIdleTimeout, 0),
                    ("SUB_DISK", NvmePrimaryLatencyTolerance, 0),
                    ("SUB_DISK", NvmeSecondaryLatencyTolerance, 0),
                    ("SUB_DISK", NvmeNoppme, 0),
                    ("SUB_VIDEO", "VIDEOIDLE", 0),
                    ("SUB_SLEEP", "STANDBYIDLE", 0),
                    ("SUB_SLEEP", "HIBERNATEIDLE", 0),
                    ("2a737441-1930-4402-8d77-b2bebba308a3", "0853a681-27c8-4100-a2fd-82013e970683", mobile ? 1 : 0),
                    ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0),
                    (CpuSubgroup, PerfAutonomous, 1),
                    (CpuSubgroup, PerfIncPolicy, adaptive.IncPolicy),
                    (CpuSubgroup, PerfDecPolicy, adaptive.DecPolicy),
                    (CpuSubgroup, PerfIncThreshold, adaptive.IncThreshold),
                    (CpuSubgroup, PerfDecThreshold, adaptive.DecThreshold),
                    (CpuSubgroup, PerfCheck, adaptive.PerfCheckMs),
                    (CpuSubgroup, CoreParkMin, adaptive.CoreMin),
                    (CpuSubgroup, CoreParkMax, 100),
                    (CpuSubgroup, CoreParkIncPolicy, 2),
                    (CpuSubgroup, CoreParkDecPolicy, 0),
                    (CpuSubgroup, CoreParkIncTime, 1),
                    (CpuSubgroup, CoreParkDecTime, 10),
                    (CpuSubgroup, LatencyHintUnpark, 100),
                    (CpuSubgroup, LatencyHintEpp, 10),
                    (CpuSubgroup, LatencyHintPerf, 100),
                    (CpuSubgroup, PerfDutyCycling, 0),
                    (CpuSubgroup, IdleDisable, 0),
                    ("SUB_SLEEP", "RTCWAKE", 2),
                    ("SUB_SLEEP", "HYBRIDSLEEP", 0),
                    ("SUB_SLEEP", "AWAYMODE", 0),
                    ("9596fb26-9850-41fd-ac3e-f7c3c00afd4b", "10778347-1370-4ee0-8bbd-33bdacaade49", 1),
                    ("9596fb26-9850-41fd-ac3e-f7c3c00afd4b", "34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4", 0)
                };
                var verifyPerf = System.Diagnostics.Stopwatch.StartNew();
                var readBackMismatches = await VerifyPowerValuesBatchAsync(newGuid, verifyItems, ct);
                if (readBackMismatches.Count > 0)
                {
                    LogService.Info("performance", $"POWER_READBACK_RETRY count={readBackMismatches.Count}");
                    int retryNative = 0;
                    foreach (var item in readBackMismatches)
                    {
                        // The first pass already writes natively, so the retry has no
                        // reason to launch a process per setting when the core answers.
                        if (TryWritePlanAcValueNative(
                                newGuid, item.Subgroup, item.Setting, item.Expected, powerAliases))
                        {
                            retryNative++;
                            continue;
                        }
                        await RequirePowerCfgAsync(
                            $"/setacvalueindex {newGuid} {item.Subgroup} {item.Setting} {item.Expected}", ct);
                    }
                    LogService.Info("performance", $"POWER_READBACK_RETRY_NATIVE writes={retryNative} of={readBackMismatches.Count}");
                    if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(newGuid)))
                        await RequirePowerCfgAsync($"/setactive {newGuid}", ct);
                    var remainingMismatches = await VerifyPowerValuesBatchAsync(newGuid, verifyItems, ct);
                    if (remainingMismatches.Count > 0)
                    {
                        var item = remainingMismatches[0];
                        throw new InvalidOperationException(
                            $"Read-back {item.Setting} nepotvrdil hodnotu {item.Expected} ani po opakování zápisu.");
                    }
                }
                LogService.Info("performance", $"POWER_READBACK_BATCH count={verifyItems.Length} ms={verifyPerf.ElapsedMilliseconds}");
                progressStep = 44; Report("Ověření", "Read-back hlavních Adaptive CPU V3 hodnot je v pořádku.", 96);
                progressStep = 44;
                Report("Persistence", "Ověřuji Power Plan guard před úklidem duplicit…", 98);
                await EnsureGuardThenCleanupPerformanceDuplicatesAsync(
                    newGuid, duplicateGuids,
                    (guid, t) => PowerPlanGuardService.EnsureAsync(guid, t),
                    async t =>
                    {
                        // Fallback for a core without the scheme read: the tool's
                        // own answer, verified by the same managed checks.
                        var current = await ProcessRunner.RunAsync(
                            "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), t)
                            .ConfigureAwait(false);
                        return (current.Success, current.StdOut + current.StdErr);
                    },
                    (plan, duplicate) =>
                        TryEnsureDuplicatePowerPlanDeletionStillSafeNative(plan, duplicate),
                    async (guid, t) =>
                    {
                        // PowerDeleteScheme is the API behind `powercfg /delete`;
                        // the active scheme and an older native core stay on the
                        // privileged process path, which reports the same success.
                        if (Guid.TryParse(guid, out Guid duplicate) &&
                            RustNativeCore.TryDeletePowerScheme(duplicate, out int deleteCode) &&
                            deleteCode == 0)
                        {
                            LogService.Info("power", $"Removed duplicate Spankyho Performance guid={guid}");
                            return true;
                        }

                        var del = await PrivilegedProcessRunner.RunAsync(
                            "powercfg.exe", $"/delete {guid}", TimeSpan.FromSeconds(12), t)
                            .ConfigureAwait(false);
                        if (del.Success)
                            LogService.Info("power", $"Removed duplicate Spankyho Performance guid={guid}");
                        else
                            LogService.Error("power", $"Duplicate cleanup failed guid={guid}: {del.StdErr}{del.StdOut}");
                        return del.Success;
                    },
                    failure => LogService.Error("power", failure),
                    () => guardCommitted = true, ct).ConfigureAwait(false);
                PowerPlanStateService.InvalidateCache();
                progressStep = 45; Report("Hotovo", "Power plán byl aplikován. Probíhá finální UI read-back…", 100);
                LogService.Info("power", $"Performance profile verified guid={newGuid} reused={!createdNew} cpu={cpu} vendor={vendor} arch={adaptive.Architecture} logical={adaptive.LogicalProcessors} epp={epp}");
                return $"CPU: {cpu}\nPlatforma: {(mobile ? "Notebook" : "Desktop")}\nHW profil: {adaptive.Architecture} • {adaptive.LogicalProcessors} logical CPU\nAdaptive CPU V3: {vendor}\nCPU minimum/max: 5 / 100 %\nEPP: {epp}\nBoost: Efficient Aggressive\nCPPC autonomous: Enabled\nPerformance increase/decrease: Rocket / Single\nThresholds: {adaptive.IncThreshold}% / {adaptive.DecThreshold}%\nCore parking min/max: {adaptive.CoreMin}% / 100%\nLatency hint: 100% unpark, EPP 0, perf 100\nDuty cycling: Disabled\nCPU idle states: Enabled\nWake timers: Important only\nHybrid sleep: Off\nAway mode: Off\nVideo playback: Performance / Quality\nDisplay/Disk/Sleep/Hibernate timeout: Never na AC\nNVMe APST/NOPPME: Off na AC\nUSB suspend: {(mobile ? "Windows/úsporný" : "Off na AC")}\nWi-Fi: Maximum Performance na AC\nPower plan byl aktivován a ověřen read-backem.\nPersistence: Power Plan guard ho 30 s po přihlášení znovu aktivuje.";
            }
            catch
            {
                // Once persistence has been committed, rolling back the
                // active scheme or removing its target would make the
                // configured guard inconsistent with the profile.
                if (guardCommitted)
                {
                    LogService.Error("power",
                        "Performance guard committed; rollback skipped after later failure.");
                    throw;
                }
                if (!createdNew && !string.IsNullOrWhiteSpace(newGuid) && rollbackValues.Count > 0)
                {
                    try
                    {
                        await RestorePerformancePowerValuesAsync(newGuid, rollbackValues)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("power", "Rollback power values threw", ex);
                    }
                }
                if (!string.IsNullOrWhiteSpace(originalGuid))
                {
                    try
                    {
                        bool restored = Guid.TryParse(originalGuid, out Guid previous)
                            ? RustNativeCore.TrySetActivePowerScheme(previous)
                            : false;
                        if (!restored)
                        {
                            var rollback = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/setactive {originalGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                            if (!rollback.Success) LogService.Error("power", "Rollback active scheme failed: " + rollback.StdErr + rollback.StdOut);
                        }
                        if (!Guid.TryParse(originalGuid, out Guid expected))
                            LogService.Error("power", "Rollback active scheme má neplatné GUID.");
                        else if (!RustNativeCore.TryGetActivePowerScheme(out Guid actual))
                            LogService.Error("power", "Rollback active scheme read-back není dostupný.");
                        else if (actual != expected)
                            LogService.Error("power",
                                $"Rollback active scheme neprošel read-back expected={expected:D} actual={actual:D}.");
                    }
                    catch (Exception ex) { LogService.Error("power", "Rollback active scheme threw", ex); }
                }
                if (createdNew && !string.IsNullOrWhiteSpace(newGuid))
                {
                    try
                    {
                        bool removed = Guid.TryParse(newGuid, out Guid created)
                            && RustNativeCore.TryDeletePowerScheme(created, out int deleteCode) && deleteCode == 0;
                        if (!removed)
                        {
                            var cleanup = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/delete {newGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                            if (!cleanup.Success) LogService.Error("power", "Rollback cleanup failed: " + cleanup.StdErr + cleanup.StdOut);
                        }
                    }
                    catch (Exception ex) { LogService.Error("power", "Rollback cleanup threw", ex); }
                }
                throw;
            }
            finally
            {
                // The rollback path switches the active scheme back and deletes
                // the created plan, then throws without ever reaching the
                // success invalidation; every exit must stop vouching for
                // cached power readings.
                PowerPlanStateService.InvalidateCache();
            }
        }, TimeSpan.FromSeconds(90), token);
    }

    private static bool TryParseSetAcValueArgs(string args, out string subgroup, out string setting, out int value)
    {
        subgroup = string.Empty;
        setting = string.Empty;
        value = 0;
        // The native rule splits the same argument into the same three fields and
        // leaves the number to this side, so a value the parser rejects is no
        // argument on both paths; it only abstains on a text the two engines
        // could read differently.
        if (RustNativeCore.TryReadSetAcValueFields(
                args, out string nativeGroup, out string nativeSetting, out string nativeValue))
        {
            if (nativeValue.Length == 0 || !int.TryParse(nativeValue, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value)) return false;
            subgroup = nativeGroup;
            setting = nativeSetting;
            return true;
        }
        var match = SetAcValueIndexArgsRegex().Match(args ?? string.Empty);
        if (!match.Success || !int.TryParse(match.Groups["val"].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value)) return false;
        subgroup = match.Groups["group"].Value;
        setting = match.Groups["setting"].Value;
        return true;
    }

    private static bool IsPowerSettingSupported(
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        RegistryKey? powerSettings)
    {
        return IsPowerSettingSupported(
            ResolvePowerToken(subgroup, aliases), ResolvePowerToken(setting, aliases), powerSettings);
    }

    private static bool IsPowerSettingSupported(
        string subgroupGuid, string settingGuid, RegistryKey? powerSettings)
    {
        if (!Guid.TryParse(subgroupGuid, out _) || !Guid.TryParse(settingGuid, out _)) return true;
        // A PowerSettings parent that cannot be opened cannot yield any leaf either,
        // which is what the full HKLM walk used to report key by key.
        if (powerSettings == null) return false;
        try
        {
            using var key = powerSettings.OpenSubKey($@"{subgroupGuid}\{settingGuid}");
            return key != null;
        }
        catch { return true; }
    }

    private static bool TryReadPlanAcValueFromRegistry(
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        RegistryKey? schemeKey,
        out int value)
    {
        value = 0;
        if (schemeKey == null) return false;
        string subgroupGuid = ResolvePowerToken(subgroup, aliases);
        string settingGuid = ResolvePowerToken(setting, aliases);
        if (!Guid.TryParse(subgroupGuid, out _) || !Guid.TryParse(settingGuid, out _)) return false;
        try
        {
            using var key = schemeKey.OpenSubKey($@"{subgroupGuid}\{settingGuid}");
            object? raw = key?.GetValue("ACSettingIndex");
            if (raw == null) return false;
            value = Convert.ToInt32(raw);
            return true;
        }
        catch { return false; }
    }

    private static async Task RequirePowerCfgAsync(string args, CancellationToken token)
    {
        var r = await PrivilegedProcessRunner.RunAsync("powercfg.exe", args, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException((r.StdErr + " " + r.StdOut).Trim());
    }

    private static async Task RestorePerformancePowerValuesAsync(
        string guid,
        IReadOnlyList<(string Subgroup, string Setting, int Original)> values)
    {
        if (!Guid.TryParse(guid, out Guid scheme))
            throw new InvalidOperationException("Rollback power values nemá platné GUID schématu.");
        using RegistryKey? schemeKey = Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{guid}");
        int failures = 0;

        foreach (var item in values.Reverse())
        {
            try
            {
                bool restored = false;
                if (item.Original >= 0 &&
                    Guid.TryParse(item.Subgroup, out Guid subgroup) &&
                    Guid.TryParse(item.Setting, out Guid setting) &&
                    RustNativeCore.TryWriteAcPowerValueIndex(
                        scheme, subgroup, setting, (uint)item.Original, out int writeCode) &&
                    writeCode == 0 &&
                    RustNativeCore.TryReadAcPowerValueIndex(
                        scheme, subgroup, setting, out uint nativeRead) &&
                    nativeRead == (uint)item.Original)
                    restored = true;

                if (!restored)
                    await RequirePowerCfgAsync(
                        $"/setacvalueindex {guid} {item.Subgroup} {item.Setting} {item.Original}",
                        CancellationToken.None).ConfigureAwait(false);

                bool confirmed = false;
                if (Guid.TryParse(item.Subgroup, out Guid confirmSubgroup) &&
                    Guid.TryParse(item.Setting, out Guid confirmSetting) &&
                    RustNativeCore.TryReadAcPowerValueIndex(
                        scheme, confirmSubgroup, confirmSetting, out uint confirmedNative) &&
                    confirmedNative == (uint)item.Original)
                    confirmed = true;

                if (!confirmed && schemeKey != null)
                {
                    using var key = schemeKey.OpenSubKey($@"{item.Subgroup}\{item.Setting}");
                    object? raw = key?.GetValue("ACSettingIndex");
                    confirmed = raw != null && Convert.ToInt32(raw) == item.Original;
                }

                if (!confirmed)
                {
                    failures++;
                    LogService.Error("power",
                        $"Rollback power value neprošel read-back {item.Setting} original={item.Original}.");
                }
            }
            catch (Exception ex)
            {
                failures++;
                LogService.Error("power", $"Rollback power value selhal {item.Setting}", ex);
            }
        }

        if (failures > 0)
            throw new InvalidOperationException(
                $"Rollback power values nepotvrdil {failures} z {values.Count} hodnot.");
    }

    private static async Task<IReadOnlyList<(string Subgroup, string Setting, int Expected)>> VerifyPowerValuesBatchAsync(
        string guid,
        IReadOnlyList<(string Subgroup, string Setting, int Expected)> items,
        CancellationToken token)
    {
        var aliases = await ReadPowerAliasesAsync(token).ConfigureAwait(false);
        var fallback = new List<(string Subgroup, string Setting, int Expected)>();
        var mismatches = new List<(string Subgroup, string Setting, int Expected)>();
        using RegistryKey? powerSettings = Registry.LocalMachine.OpenSubKey(PowerSettingsRoot);
        using RegistryKey? schemeKey = Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{guid}");
        // Nečitelný výčet nastavení není totéž jako „žádné nastavení zde není".
        // Bez tohoto zastavení by každá položka skončila jako „nepodporovaná“,
        // seznam neshod zůstal prázdný a volající ohlásil ověřeno bez jediné
        // kontroly.
        if (powerSettings == null)
            throw new InvalidOperationException(
                "Nelze otevřít výčet nastavení napájení; read-back hodnot proběhl bez ověření.");

        foreach (var item in items)
        {
            string subgroup = ResolvePowerToken(item.Subgroup, aliases);
            string setting = ResolvePowerToken(item.Setting, aliases);
            if (!IsPowerSettingSupported(subgroup, setting, powerSettings))
                continue;

            if (!Guid.TryParse(subgroup, out _) || !Guid.TryParse(setting, out _) || schemeKey == null)
            {
                fallback.Add(item);
                continue;
            }

            try
            {
                using var key = schemeKey.OpenSubKey($@"{subgroup}\{setting}");
                object? raw = key?.GetValue("ACSettingIndex");
                if (raw == null)
                {
                    fallback.Add(item);
                    continue;
                }

                int actual = Convert.ToInt32(raw);
                if (actual != item.Expected)
                    mismatches.Add(item);
            }
            catch
            {
                fallback.Add(item);
            }
        }

        if (fallback.Count > 0)
        {
            bool[] fallbackResults = await Task.WhenAll(fallback.Select(x =>
                VerifyPowerValueFallbackAsync(guid, x.Subgroup, x.Setting, x.Expected, token))).ConfigureAwait(false);
            for (int i = 0; i < fallback.Count; i++)
            {
                if (!fallbackResults[i])
                    mismatches.Add(fallback[i]);
            }
            LogService.Info("performance", $"POWER_READBACK_FALLBACK count={fallback.Count}");
        }
        return mismatches;
    }

    private static string ResolvePowerToken(string token, IReadOnlyDictionary<string, string> aliases)
    {
        if (Guid.TryParse(token, out Guid parsed)) return parsed.ToString("D");
        if (string.Equals(token, "AWAYMODE", StringComparison.OrdinalIgnoreCase)) return AwayMode;
        return aliases.TryGetValue(token, out string? resolved) ? resolved : token;
    }

    /// Writes one AC value through `PowerWriteACValueIndex`, the API behind
    /// `powercfg /setacvalueindex`. Tokens resolve through the cached alias map,
    /// so an unresolved token, an older native core or a refused write all yield
    /// false and the caller still runs powercfg.
    private static bool TryWritePlanAcValueNative(
        string scheme,
        string subgroup,
        string setting,
        int value,
        IReadOnlyDictionary<string, string> aliases)
    {
        if (value < 0) return false;
        if (!TryResolvePowerGuid(scheme, aliases, out Guid schemeGuid)) return false;
        if (!TryResolvePowerGuid(subgroup, aliases, out Guid subgroupGuid)) return false;
        if (!TryResolvePowerGuid(setting, aliases, out Guid settingGuid)) return false;
        return RustNativeCore.TryWriteAcPowerValueIndex(
            schemeGuid, subgroupGuid, settingGuid, (uint)value, out int code) && code == 0;
    }

    /// Creates the performance plan through `PowerDuplicateScheme`, the API
    /// behind `powercfg /duplicatescheme SCHEME_BALANCED`.
    private static bool TryDuplicateBalancedSchemeNative(
        IReadOnlyDictionary<string, string> aliases,
        out string newGuid)
    {
        newGuid = string.Empty;
        if (!TryResolvePowerGuid("SCHEME_BALANCED", aliases, out Guid source)) return false;
        if (!RustNativeCore.TryDuplicatePowerScheme(source, out Guid created, out int code)) return false;
        if (code != 0 || created == Guid.Empty) return false;
        newGuid = created.ToString("D");
        return true;
    }

    private static bool TryResolvePowerGuid(
        string token,
        IReadOnlyDictionary<string, string> aliases,
        out Guid guid) =>
        Guid.TryParse(ResolvePowerToken(token, aliases), out guid);

    /// Proves the native power, DNS and task mutation calls against the live
    /// system and leaves it exactly as found. Values are written only on a scheme
    /// and a task this smoke created itself, both deleted afterwards; the active
    /// plan is never activated, so no live power setting changes.
    internal static async Task RunNativeMutationSmokeAsync()
    {
        if (!RustNativeCore.IsAvailable)
            throw new InvalidOperationException("Nativní jádro není dostupné.");

        var aliases = await ReadPowerAliasesAsync(CancellationToken.None).ConfigureAwait(false);
        if (!RustNativeCore.TryGetActivePowerScheme(out Guid activeBefore))
            throw new InvalidOperationException("Nelze přečíst aktivní power plán.");
        Guid[] schemesBefore = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);

        if (!TryDuplicateBalancedSchemeNative(aliases, out string tempScheme))
            throw new InvalidOperationException("PowerDuplicateScheme nevytvoil ověřovací schéma.");
        Guid temp = Guid.Parse(tempScheme);

        var samples = new (string Subgroup, string Setting, int Value)[]
        {
            ("SUB_DISK", "DISKIDLE", 0),
            ("SUB_VIDEO", "VIDEOIDLE", 0),
            ("SUB_SLEEP", "STANDBYIDLE", 0),
            ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100)
        };
        Exception? probeFailure = null;
        try
        {
            foreach (var sample in samples)
            {
                if (!TryWritePlanAcValueNative(tempScheme, sample.Subgroup, sample.Setting, sample.Value, aliases))
                    throw new InvalidOperationException(
                        $"PowerWriteACValueIndex {sample.Subgroup}/{sample.Setting} selhal.");
                if (!TryReadPlanAcValueNative(temp, sample.Subgroup, sample.Setting, aliases, out int read) ||
                    read != sample.Value)
                    throw new InvalidOperationException(
                        $"Read-back {sample.Subgroup}/{sample.Setting} vrátil {read}, očekáváno {sample.Value}.");
            }

            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                _ = TryWritePlanAcValueNative(tempScheme, samples[i].Subgroup, samples[i].Setting, samples[i].Value, aliases);
            nativeWatch.Stop();

            var toolWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                await RequirePowerCfgAsync(
                    $"/setacvalueindex {tempScheme} {samples[i].Subgroup} {samples[i].Setting} {samples[i].Value}",
                    CancellationToken.None).ConfigureAwait(false);
            toolWatch.Stop();
            LogService.Info("power",
                $"NATIVE_POWER_AB writes={samples.Length} nativeMs={nativeWatch.ElapsedMilliseconds} toolMs={toolWatch.ElapsedMilliseconds}");

            // The apply path reads the scheme inventory twice, so price that read
            // against the tool here and prove the two agree on the same set.
            var schemeNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] nativeSchemes = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);
            schemeNativeWatch.Stop();
            var schemeToolWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] toolSchemes = await ListPowerSchemeGuidsWithToolAsync().ConfigureAwait(false);
            schemeToolWatch.Stop();
            bool schemeParity = nativeSchemes.Order().SequenceEqual(toolSchemes.Order());
            LogService.Info("power",
                $"NATIVE_SCHEME_LIST nativeMs={schemeNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={schemeToolWatch.ElapsedMilliseconds} schemes={nativeSchemes.Length} " +
                $"toolSchemes={toolSchemes.Length} parity={(schemeParity ? "ok" : "MISMATCH")}");
            if (!schemeParity)
                throw new InvalidOperationException("Native inventura schémat neodpovídá powercfg /list.");

            // The restore paths now re-apply the active scheme natively. Proving
            // that without changing the live plan means writing the GUID that is
            // already active, which is the idempotent case: the read-back has to
            // answer the same GUID and the machine stays as found.
            if (!RustNativeCore.TrySetActivePowerScheme(activeBefore) ||
                !RustNativeCore.TryGetActivePowerScheme(out Guid reapplied) ||
                reapplied != activeBefore)
                throw new InvalidOperationException("Idempotentní aktivace stejného schématu neprošla.");
            LogService.Info("power", "NATIVE_SETACTIVE reapplied=ok");

            // The apply path takes its preflight from the native inventory now, so the
            // two must name the same active scheme and the same duplicates; the tool
            // preflight is the fail-closed reference it has to match.
            var preflightNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            PerformanceApplyPreflight? preflightNative = TryBuildPerformanceApplyPreflightNative();
            preflightNativeWatch.Stop();
            var preflightToolWatch = System.Diagnostics.Stopwatch.StartNew();
            var toolActive = await ProcessRunner.RunAsync(
                "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            var toolList = await ProcessRunner.RunAsync(
                "powercfg.exe", "/list", TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
            preflightToolWatch.Stop();
            PerformanceApplyPreflight preflightTool = BuildPerformanceApplyPreflight(
                toolActive.Success, toolActive.StdOut + toolActive.StdErr,
                toolList.Success, toolList.StdOut + "\n" + toolList.StdErr);
            bool preflightParity = preflightNative != null &&
                string.Equals(preflightNative.ActiveGuid, preflightTool.ActiveGuid, StringComparison.OrdinalIgnoreCase) &&
                preflightNative.ReusableGuids.Order()
                    .SequenceEqual(preflightTool.ReusableGuids.Order(), StringComparer.OrdinalIgnoreCase);
            LogService.Info("power",
                $"NATIVE_PREFLIGHT nativeMs={preflightNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={preflightToolWatch.ElapsedMilliseconds} " +
                $"reusable={(preflightNative is null ? "unreadable" : preflightNative.ReusableGuids.Length.ToString())} " +
                $"toolReusable={preflightTool.ReusableGuids.Length} active={preflightTool.ActiveGuid} " +
                $"parity={(preflightParity ? "ok" : "MISMATCH")}");
            if (!preflightParity)
                throw new InvalidOperationException("Nativní preflight neodpovídá preflightu z powercfg.");

            // Same comparison the apply path now makes after activating a plan: the
            // native read-back has to confirm the scheme that is genuinely active.
            if (!TryEnsureAppliedPowerSchemeReadbackNative(activeBefore.ToString("D")))
                throw new InvalidOperationException("Nativní read-back aktivního schématu nebyl dostupný.");
            LogService.Info("power", "NATIVE_READBACK active=ok");

            if (!RustNativeCore.TryFlushDnsCache(out int dnsCode) || dnsCode != 0)
                throw new InvalidOperationException($"DnsFlushResolverCache vrátil {dnsCode}.");
        }
        catch (Exception ex) { probeFailure = ex; }

        // Cleanup runs before any reported failure so a half-finished probe can
        // never leave the temporary scheme behind, and the first failure stays
        // authoritative instead of being replaced from a finally block.
        string? cleanupError = await TryRemoveProbeSchemeAndVerifyAsync(
            temp, schemesBefore, activeBefore).ConfigureAwait(false);
        if (probeFailure is not null) throw probeFailure;
        if (cleanupError is not null) throw new InvalidOperationException(cleanupError);

        await RunTaskMutationSmokeAsync().ConfigureAwait(false);
        LogService.Info("power", "NATIVE_MUTATION_SMOKE_OK scheme=temporary-deleted dns=flushed task=registered-deleted");
    }

    private static async Task<string?> TryRemoveProbeSchemeAndVerifyAsync(
        Guid temp, Guid[] schemesBefore, Guid activeBefore)
    {
        try
        {
            bool removed = RustNativeCore.TryDeletePowerScheme(temp, out int deleteCode) && deleteCode == 0;
            Guid[] schemesAfter = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);
            bool activeUnchanged = RustNativeCore.TryGetActivePowerScheme(out Guid activeAfter)
                && activeAfter == activeBefore;
            return !removed || !activeUnchanged ||
                !schemesBefore.Order().SequenceEqual(schemesAfter.Order())
                ? $"Úklid ověřovacího schéma neprošel removed={removed} active={activeUnchanged} " +
                  $"before={schemesBefore.Length} after={schemesAfter.Length} code=0x{deleteCode:X8}"
                : null;
        }
        catch (Exception ex)
        {
            return "Úklid ověřovacího schéma selhal: " + ex.Message;
        }
    }

    private static bool TryReadPlanAcValueNative(
        Guid scheme,
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        out int value)
    {
        value = -1;
        if (!TryResolvePowerGuid(subgroup, aliases, out Guid sub)) return false;
        if (!TryResolvePowerGuid(setting, aliases, out Guid set)) return false;
        if (!RustNativeCore.TryReadAcPowerValueIndex(scheme, sub, set, out uint read) ||
            read > int.MaxValue)
        {
            // 0xffffffff je platný uint, ale jako záporné číslo by se uložilo do
            // rollbacku a powercfg by takovou hodnotu odmítl.
            return false;
        }
        value = (int)read;
        return true;
    }

    private static async Task<Guid[]> ListPowerSchemeGuidsAsync()
    {
        // One PowerEnumerate pass returns the same scheme set the tool prints, so
        // the twice-per-apply inventory no longer needs a process. The refusal of
        // an older native core keeps the verified tool path.
        IReadOnlyList<(Guid Guid, bool Active, string Name)>? native =
            RustNativeCore.TryGetPowerSchemeSnapshot();
        if (native != null)
        {
            Guid[] ids = new Guid[native.Count];
            for (int i = 0; i < native.Count; i++) ids[i] = native[i].Guid;
            return ids;
        }

        return await ListPowerSchemeGuidsWithToolAsync().ConfigureAwait(false);
    }

    /// Tool-only inventory, kept for an older native core and as the A/B baseline
    /// of the native scheme list in <see cref="RunNativeMutationSmokeAsync"/>.
    private static async Task<Guid[]> ListPowerSchemeGuidsWithToolAsync()
    {
        var list = await ProcessRunner.RunAsync(
            "powercfg.exe", "/list", TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
        if (!list.Success) throw new InvalidOperationException("powercfg /list selhal.");

        var ids = new List<Guid>();
        foreach (string line in (list.StdOut + "\n" + list.StdErr)
            .Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParsePowerSchemeInventoryRow(line, out Guid scheme, out _)) ids.Add(scheme);
        }
        if (ids.Count == 0) throw new InvalidOperationException("powercfg /list nevrátil žádný power plán.");
        return ids.ToArray();
    }

    /// Registers one never-firing task, compares the native probe with the COM
    /// runtime state and deletes it again, so the scheduler ends with the same
    /// set of tasks it started with.
    private static async Task RunTaskMutationSmokeAsync()
    {
        const string TaskName = "SpankyhoOptimizer-NativeMutationSmoke";
        // RegisterTask rejects a ServiceAccount principal from a non-SYSTEM
        // author, so the probe uses the same InteractiveToken shape the fan
        // agent task ships with. The 2099 trigger never fires.
        string sid = System.Net.WebUtility.HtmlEncode(
            System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? string.Empty);
        string xml =
            $$"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Spankyho Optimizer native mutation smoke</Description></RegistrationInfo>
              <Triggers><CalendarTrigger><StartBoundary>2099-01-01T00:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{{sid}}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings><AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>true</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority></Settings>
              <Actions Context="Author"><Exec><Command>cmd.exe</Command><Arguments>/c rem</Arguments></Exec></Actions>
            </Task>
            """;

        if (!RustNativeCore.TryRegisterTaskFromXml(TaskName, xml, out int registerCode) || registerCode != 0)
            throw new InvalidOperationException($"RegisterTask vrátil 0x{registerCode:X8}.");

        Exception? probeFailure = null;
        string toggleEvidence = "toggle=skipped";
        string principalEvidence = "systemPrincipal=not-run";
        try
        {
            if (!RustNativeCore.TryGetTaskState(TaskName, out bool registered, out bool enabled))
                throw new InvalidOperationException("Native probe Task Scheduler nedostal odpověď.");
            if (!registered)
                throw new InvalidOperationException("Native probe nevidí právě registrovanou úlohu.");

            TaskRuntimeState viaCom = await Task.Run(
                () => TaskSchedulerComService.GetRuntimeState(TaskName, CancellationToken.None))
                .ConfigureAwait(false);
            if (viaCom.Enabled != enabled)
                throw new InvalidOperationException(
                    $"Parita stavu úlohy se liší: native={enabled} COM={viaCom.Enabled}.");

            // The guard task stays on schtasks: RegisterTask refuses a SYSTEM
            // principal written by a non-SYSTEM author, so the power plan guard
            // cannot be registered natively. Recorded, not asserted, because the
            // same call run as SYSTEM is allowed and leaves a task to clean up.
            const string PrincipalTaskName = "SpankyhoOptimizer-NativePrincipalProbe";
            string systemXml = xml
                .Replace("<UserId>" + sid + "</UserId>", "<UserId>S-1-5-18</UserId>")
                .Replace("<LogonType>InteractiveToken</LogonType>", "<LogonType>ServiceAccount</LogonType>")
                .Replace("<RunLevel>HighestAvailable</RunLevel>", "<RunLevel>Limited</RunLevel>");
            bool asked = RustNativeCore.TryRegisterTaskFromXml(PrincipalTaskName, systemXml, out int principalCode);
            if (asked && principalCode == 0)
            {
                if (!RustNativeCore.TryDeleteTask(PrincipalTaskName, out int probeDeleteCode) ||
                    probeDeleteCode != 0 || TaskSchedulerComService.TryGetTaskXml(PrincipalTaskName) is not null)
                    throw new InvalidOperationException(
                        $"Odstranění sondovací SYSTEM úlohy nebylo potvrzeno (0x{probeDeleteCode:X8}).");
            }
            principalEvidence = asked
                ? $"systemPrincipal=0x{(uint)principalCode:X8}" + (principalCode == 0 ? " cleaned=ok" : " refused")
                : "systemPrincipal=no-native";

            // SetEnabled is the same scheduler property schtasks /Change writes, so
            // the native write must show up in both readers and the tool must still
            // be able to hand the task back. Timed in one process, one build.
            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            if (!RustNativeCore.TrySetTaskEnabled(TaskName, false, out int disableCode) || disableCode != 0)
                throw new InvalidOperationException($"SetEnabled(false) vrátil 0x{disableCode:X8}.");
            nativeWatch.Stop();
            if (!RustNativeCore.TryGetTaskState(TaskName, out _, out bool afterNativeDisable) ||
                afterNativeDisable)
                throw new InvalidOperationException("Native zakázání se neodrazilo ve stavu úlohy.");
            TaskRuntimeState comAfterDisable = await Task.Run(
                () => TaskSchedulerComService.GetRuntimeState(TaskName, CancellationToken.None))
                .ConfigureAwait(false);
            if (comAfterDisable.Enabled)
                throw new InvalidOperationException("COM vidí úlohu povolenou po native zákazu.");

            var toolWatch = System.Diagnostics.Stopwatch.StartNew();
            var toolEnable = await ProcessRunner.RunAsync(
                "schtasks.exe", $"/Change /TN \"{TaskName}\" /Enable",
                TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            toolWatch.Stop();
            if (!toolEnable.Success)
                throw new InvalidOperationException("schtasks /Change /Enable selhal: " +
                    (toolEnable.StdErr + toolEnable.StdOut).Trim());
            if (!RustNativeCore.TryGetTaskState(TaskName, out _, out bool afterToolEnable) ||
                !afterToolEnable)
                throw new InvalidOperationException("Nástrojové povolení se neodrazilo ve stavu úlohy.");
            toggleEvidence =
                $"toggle nativeMs={nativeWatch.ElapsedMilliseconds} toolMs={toolWatch.ElapsedMilliseconds}";
        }
        catch (Exception ex) { probeFailure = ex; }

        string? cleanupError = null;
        if (!RustNativeCore.TryDeleteTask(TaskName, out int deleteCode) || deleteCode != 0)
            cleanupError = $"DeleteTask vrátil 0x{deleteCode:X8}.";
        else if (TaskSchedulerComService.TryGetTaskXml(TaskName) is not null)
            cleanupError = "Ověřovací úloha po odstranění stále existuje.";
        if (probeFailure is not null) throw probeFailure;
        if (cleanupError is not null) throw new InvalidOperationException(cleanupError);

        LogService.Info("tasks",
            $"NATIVE_TASK_MUTATION_SMOKE register=0x{registerCode:X8} parity=com read-back=ok {principalEvidence} {toggleEvidence} deleted=ok");
    }

    private static async Task<bool> VerifyPowerValueFallbackAsync(
        string guid, string subgroup, string setting, int expectedDecimal, CancellationToken token)
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"/qh {guid} {subgroup} {setting}", TimeSpan.FromSeconds(12), token).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException("Nelze ověřit power setting " + setting + ".");
        // /qh kromě hodnoty tiskne i minimum, maximum a krok, takže podřetec
        // 0x00000000 nebo 0x00000001 sedí vždy a neúspěšný zápis se tváří
        // ověřeně. Na řádku s indexem je jediná AC hodnota, proto se srovnává
        // číslem; výstup bez tohoto řádku je neověřené nastavení, ne shoda.
        Match fallbackValue = AcPowerSettingIndexRegex().Match(r.StdOut);
        return fallbackValue.Success &&
            Convert.ToInt32(fallbackValue.Groups["hex"].Value, 16) == expectedDecimal;
    }

    private static readonly object PowerAliasCacheLock = new();
    private static IReadOnlyDictionary<string, string>? _powerAliasCache;

    private static async Task<IReadOnlyDictionary<string, string>> ReadPowerAliasesAsync(CancellationToken token)
    {
        lock (PowerAliasCacheLock)
            if (_powerAliasCache != null) return _powerAliasCache;

        // The alias map decides whether a power read or write can be answered by
        // the native API at all, so the child process was on the path of every
        // plan apply. NativeCore holds the same table; the tool stays for an
        // older core.
        IReadOnlyList<RustNativeCore.PowerAliasRow>? native = RustNativeCore.TryGetPowerAliasRows();
        if (native is { Count: > 0 })
        {
            var nativeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RustNativeCore.PowerAliasRow row in native)
                nativeMap[row.Symbol] = row.Identifier;
            LogService.Info("performance",
                $"POWER_ALIASES provider=NativeCore aliases={nativeMap.Count}");
            lock (PowerAliasCacheLock)
                return _powerAliasCache ??= nativeMap;
        }

        var map = await ReadPowerAliasesFallbackAsync(token).ConfigureAwait(false);
        LogService.Info("performance", $"POWER_ALIASES provider=powercfg aliases={map.Count}");
        lock (PowerAliasCacheLock)
            return _powerAliasCache ??= map;
    }

    // Fallback for an older installed core: the tool's own text, parsed exactly
    // as before, with its own failure still reported.
    private static async Task<IReadOnlyDictionary<string, string>> ReadPowerAliasesFallbackAsync(CancellationToken token)
    {
        var result = await ProcessRunner.RunAsync("powercfg.exe", "/aliases", TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException("Nelze načíst powercfg aliasy.");

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in (result.StdOut + "\n" + result.StdErr).Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = PowerAliasLineRegex().Match(line);
            if (match.Success) map[match.Groups["alias"].Value] = match.Groups["guid"].Value;
        }
        return map;
    }

    // Pure preflight for destructive duplicate-plan cleanup. A failed or
    // unparsable /getactivescheme previously left activeGuid empty, selected
    // the first candidate and could DELETE the genuinely active scheme.
    // A failed /list could likewise be mistaken for a complete inventory.
    internal sealed record DuplicatePowerPlanCleanupPlan(
        string ActiveGuid, string? KeepGuid, string[] DeleteGuids);
}
