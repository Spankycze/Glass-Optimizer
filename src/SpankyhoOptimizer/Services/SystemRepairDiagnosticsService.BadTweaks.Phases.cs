using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{

    private static async Task EvaluateBadTweaksProbesAsync(CancellationToken token, List<string> issues, Task<IReadOnlyList<string>> bindingProbe, Task<string> bcdProbe)
    {
        // Read Microsoft_NetAdapterBindingSettingData through Windows WMI directly.
        // Avoid launching powershell.exe for an ordinary diagnostic probe.
        try
        {
            issues.AddRange(await bindingProbe.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // An unavailable WMI provider must not abort unrelated repair diagnostics
            // or be reported as an incorrectly healthy network configuration.
            LogService.Info("repair", "Native network binding query unavailable: " + ex.Message);
            issues.Add("Network binding status could not be verified");
        }

        string bcd = await bcdProbe.ConfigureAwait(false);
        bool timerOverride = RustNativeCore.TryReadBcdTimerOverride(bcd, out bool nativeOverride)
            ? nativeOverride
            : BcdDisableDynamicTickRegex().IsMatch(bcd) ||
              BcdUsePlatformClockRegex().IsMatch(bcd);
        if (timerOverride)
            issues.Add("BCD timer override (Dynamic Tick / HPET)");
    }

    private static async Task<(BadTweaksRegistry, int, bool, bool, bool, int, int, int, bool, int, int, int, bool)> ReadBadTweaksRegistryValuesAsync(CancellationToken token, List<string> issues, List<string> unverifiable, Task<MemoryStateSnapshot> memoryProbe)
    {
        BadTweaksRegistry registry = ReadBadTweaksRegistry();
        if (string.Equals(registry.BootOptimizeEnable?.ToString(), "N", StringComparison.OrdinalIgnoreCase))
            issues.Add("BootOptimizeFunction disabled");

        // Every read below coerces instead of converting: a patched tweak can be
        // REG_BINARY or REG_MULTI_SZ, and an unhandled conversion here would
        // cancel the whole scan after the issues already found. The fallback is
        // the value Windows itself uses when the entry is absent, so an
        // unreadable type is judged exactly like a missing one.
        int responsiveness = RustNativeCore.TryCoerceDword(registry.SystemResponsiveness) ?? 20;
        bool hasHung = int.TryParse(registry.HungAppTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hung);
        bool hasWaitApp = int.TryParse(registry.WaitToKillAppTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int waitApp);
        bool hasWaitSvc = int.TryParse(registry.WaitToKillServiceTimeout?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int waitSvc);
        bool hasSplitInt = registry.SvcHostSplitThresholdInKB is int split;
        int splitRaw = hasSplitInt ? (int)registry.SvcHostSplitThresholdInKB! : 0;

        int ramKb = 0;
        int splitIntValue = 0;
        bool memoryProbeOk = false;
        try
        {
            var memory = await memoryProbe.ConfigureAwait(false);
            splitIntValue = Convert.ToInt32(registry.SvcHostSplitThresholdInKB ?? 0, CultureInfo.InvariantCulture);
            ramKb = checked((int)Math.Round(memory.TotalRamGb * 1024d * 1024d));
            memoryProbeOk = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("SvcHostSplitThresholdInKB");
            LogService.Info("repair", "Read-only memory size comparison unavailable: " + ex.Message);
        }
        return (registry, responsiveness, hasHung, hasWaitApp, hasWaitSvc, splitRaw, ramKb, splitIntValue, memoryProbeOk, hung, waitApp, waitSvc, hasSplitInt);
    }
}

