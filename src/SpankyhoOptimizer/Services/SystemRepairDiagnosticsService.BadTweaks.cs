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
    private static async Task<RepairDiagnostic> CheckBadTweaksAsync(CancellationToken token)
    {
        var issues = new List<string>();
        // A probe that could not answer is not a clean result. Every provider
        // below records its name here instead of swallowing the failure, so an
        // unavailable source yields "Unknown" rather than a false "Clean".
        var unverifiable = new List<string>();

        // Start independent read-only providers once, while evaluating cheap
        // registry flags. They overlap WMI, BCD, netsh and TaskScheduler COM
        // latency rather than serially waiting between queries.
        var bindingProbe = Task.Run(() => GetDisabledActiveNetworkBindings(token), token);
        var bcdProbe = BcdEditStateService.GetCurrentAsync(token);
        var transitionProbe = NetworkTransitionStateService.GetAsync(token);
        var maintenanceProbe = new TaskSchedulerService().GetBasicAsync(false, token);
        // Overlap independent memory-state probes with the registry/service inventory.
        // Both tasks are observed below even when a provider is unavailable.
        var compressionProbe = WindowsActions.GetMemoryCompressionAsync(token);
        var memoryProbe = MemoryStateService.ReadAsync(token);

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

        var nativeInput = new RustNativeCore.RepairBadTweaksInput
        {
            GameDvrFseMode = RustNativeCore.TryCoerceDword(registry.GameDvrFseBehaviorMode) ?? -1,
            OverlayTestMode = RustNativeCore.TryCoerceDword(registry.OverlayTestMode) ?? 0,
            EnableOverlay = RustNativeCore.TryCoerceDword(registry.EnableOverlay) ?? 1,
            HasTdrDelay = registry.TdrDelay != null ? (byte)1 : (byte)0,
            AutoEndTasksIsOne = string.Equals(registry.AutoEndTasks?.ToString(), "1", StringComparison.Ordinal) ? (byte)1 : (byte)0,
            HasHungAppTimeout = hasHung ? (byte)1 : (byte)0,
            HasWaitToKillAppTimeout = hasWaitApp ? (byte)1 : (byte)0,
            HasWaitToKillServiceTimeout = hasWaitSvc ? (byte)1 : (byte)0,
            HasSvcHostSplitInt = hasSplitInt ? (byte)1 : (byte)0,
            ThumbnailAutorun = RustNativeCore.TryCoerceDword(registry.ThumbnailAutorun) ?? 3,
            ThumbnailWowAutorun = RustNativeCore.TryCoerceDword(registry.ThumbnailWowAutorun) ?? 3,
            DisablePagingExecutive = RustNativeCore.TryCoerceDword(registry.DisablePagingExecutive) ?? 0,
            SystemResponsiveness = responsiveness,
            HungAppTimeout = hung,
            WaitToKillAppTimeout = waitApp,
            WaitToKillServiceTimeout = waitSvc,
            SvcHostSplitRaw = splitRaw,
            SvcHostSplitIntValue = memoryProbeOk ? splitIntValue : 0,
            RamKb = memoryProbeOk ? ramKb : 0,
            ShippedWithReserves = RustNativeCore.TryCoerceDword(registry.ShippedWithReserves) ?? 1,
            NoAutoUpdate = RustNativeCore.TryCoerceDword(registry.NoAutoUpdate) ?? 0
        };

        if (RustNativeCore.TryRepairEvalBadTweaksRegistry(in nativeInput, out uint nativeFlags))
        {
            if ((nativeFlags & RustNativeCore.RepairFlagGameDvrFseOverride) != 0)
                issues.Add("Fullscreen Optimization compatibility override");
            if ((nativeFlags & RustNativeCore.RepairFlagMpoDisabledOverride) != 0)
                issues.Add("MPO disabled override");
            if ((nativeFlags & RustNativeCore.RepairFlagTdrDelayOverride) != 0)
                issues.Add("TdrDelay legacy GPU timeout override");
            if ((nativeFlags & RustNativeCore.RepairFlagThumbnailAutorun) != 0)
                issues.Add("Thumbnail cache auto-clean enabled");
            if ((nativeFlags & RustNativeCore.RepairFlagThumbnailWowAutorun) != 0)
                issues.Add("Thumbnail cache auto-clean enabled");

            if (RustNativeCore.TryQueryServiceStartType("MMCSS", out uint mmcssStart, out _) &&
                mmcssStart == (uint)ServiceStartMode.Disabled)
                issues.Add("MMCSS service disabled");

            if ((nativeFlags & RustNativeCore.RepairFlagDisablePagingExecutive) != 0)
                issues.Add("DisablePagingExecutive legacy tweak");
            if ((nativeFlags & RustNativeCore.RepairFlagSystemResponsivenessOverride) != 0)
                issues.Add("SystemResponsiveness legacy override=" + responsiveness);
            if ((nativeFlags & RustNativeCore.RepairFlagAutoEndTasks) != 0)
                issues.Add("AutoEndTasks aggressive shutdown override");
            if ((nativeFlags & RustNativeCore.RepairFlagHungAppTimeoutAggressive) != 0)
                issues.Add("HungAppTimeout aggressive override=" + hung);
            if ((nativeFlags & RustNativeCore.RepairFlagWaitToKillAppAggressive) != 0)
                issues.Add("WaitToKillAppTimeout aggressive override=" + waitApp);
            if ((nativeFlags & RustNativeCore.RepairFlagWaitToKillSvcOverride) != 0)
                issues.Add("WaitToKillServiceTimeout non-default override=" + waitSvc);
            if ((nativeFlags & RustNativeCore.RepairFlagSvcHostSplitUintMax) != 0)
                issues.Add("SvcHostSplitThresholdInKB forces shared service hosts (0xFFFFFFFF)");

            try
            {
                string memoryCompression = await compressionProbe.ConfigureAwait(false);
                if (!memoryCompression.Contains("True", StringComparison.OrdinalIgnoreCase))
                    issues.Add("Memory Compression disabled");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                unverifiable.Add("Memory compression");
                LogService.Info("repair", "Read-only memory compression query unavailable: " + ex.Message);
            }

            if ((nativeFlags & RustNativeCore.RepairFlagSvcHostSplitRamSized) != 0)
                issues.Add("SvcHostSplitThresholdInKB RAM-sized legacy override");

            foreach (string serviceName in new[] { "DoSvc", "UsoSvc", "WaaSMedicSvc", "StorSvc", "ClipSVC", "InstallService", "LanmanServer", "PolicyAgent", "IKEEXT", "AppReadiness" })
            {
                if (RustNativeCore.TryQueryServiceStartType(serviceName, out uint startType, out _) &&
                    startType == (uint)ServiceStartMode.Disabled)
                    issues.Add(serviceName + " service disabled");
            }

            if ((nativeFlags & RustNativeCore.RepairFlagReservedStorageDisabled) != 0)
                issues.Add("Reserved Storage disabled");

            string? raw = registry.PauseUpdatesExpiryTime?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
                issues.Add("Windows Update paused for years");
            if ((nativeFlags & RustNativeCore.RepairFlagWuNoAutoUpdate) != 0)
                issues.Add("Windows Update NoAutoUpdate legacy policy");
        }
        else
        {
            if (nativeInput.GameDvrFseMode == 2)
                issues.Add("Fullscreen Optimization compatibility override");

            if (nativeInput.OverlayTestMode == 5 || nativeInput.EnableOverlay == 0)
                issues.Add("MPO disabled override");

            if (registry.TdrDelay != null)
                issues.Add("TdrDelay legacy GPU timeout override");

            if (nativeInput.ThumbnailAutorun != 0)
                issues.Add("Thumbnail cache auto-clean enabled");
            if (nativeInput.ThumbnailWowAutorun != 0)
                issues.Add("Thumbnail cache auto-clean enabled");

            if (RustNativeCore.TryQueryServiceStartType("MMCSS", out uint mmcssStart, out _) &&
                mmcssStart == (uint)ServiceStartMode.Disabled)
                issues.Add("MMCSS service disabled");

            if (nativeInput.DisablePagingExecutive != 0)
                issues.Add("DisablePagingExecutive legacy tweak");

            if (responsiveness != 20)
                issues.Add("SystemResponsiveness legacy override=" + responsiveness);

            if (nativeInput.AutoEndTasksIsOne != 0)
                issues.Add("AutoEndTasks aggressive shutdown override");
            if (hasHung && hung <= 2000)
                issues.Add("HungAppTimeout aggressive override=" + hung);
            if (hasWaitApp && waitApp <= 2000)
                issues.Add("WaitToKillAppTimeout aggressive override=" + waitApp);
            if (hasWaitSvc && waitSvc != WindowsDefaultGuardService.ServiceShutdownDefaultMs)
                issues.Add("WaitToKillServiceTimeout non-default override=" + waitSvc);
            if (hasSplitInt && unchecked((uint)splitRaw) == uint.MaxValue)
                issues.Add("SvcHostSplitThresholdInKB forces shared service hosts (0xFFFFFFFF)");

            try
            {
                string memoryCompression = await compressionProbe.ConfigureAwait(false);
                if (!memoryCompression.Contains("True", StringComparison.OrdinalIgnoreCase))
                    issues.Add("Memory Compression disabled");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                unverifiable.Add("Memory compression");
                LogService.Info("repair", "Read-only memory compression query unavailable: " + ex.Message);
            }

            if (memoryProbeOk && splitIntValue > 0 && ramKb > 0 &&
                Math.Abs((long)splitIntValue - ramKb) <= Math.Max(65536L, ramKb / 20L))
                issues.Add("SvcHostSplitThresholdInKB RAM-sized legacy override");

            foreach (string serviceName in new[] { "DoSvc", "UsoSvc", "WaaSMedicSvc", "StorSvc", "ClipSVC", "InstallService", "LanmanServer", "PolicyAgent", "IKEEXT", "AppReadiness" })
            {
                if (RustNativeCore.TryQueryServiceStartType(serviceName, out uint startType, out _) &&
                    startType == (uint)ServiceStartMode.Disabled)
                    issues.Add(serviceName + " service disabled");
            }

            if (nativeInput.ShippedWithReserves == 0)
                issues.Add("Reserved Storage disabled");

            string? raw = registry.PauseUpdatesExpiryTime?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
                issues.Add("Windows Update paused for years");
            if (nativeInput.NoAutoUpdate == 1)
                issues.Add("Windows Update NoAutoUpdate legacy policy");
        }

        try
        {
            var transition = await transitionProbe.ConfigureAwait(false);
            // Preserve native labels rather than splitting localized netsh
            // output; a failed query is unknown, never silently treated as clean.
            string combined = transition.Combined.StdOut;
            if (!transition.Combined.Success || string.IsNullOrWhiteSpace(combined))
                unverifiable.Add("IPv6 transition/privacy");
            else if (RustNativeCore.TryReadIpv6TransitionDisabled(combined, out bool nativeDisabled)
                         ? nativeDisabled
                         : Ipv6TransitionDisabledRegex().IsMatch(combined))
                issues.Add("IPv6 transition/privacy legacy disable");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("IPv6 transition/privacy");
            LogService.Info("repair", "Read-only IPv6 transition query unavailable: " + ex.Message);
        }

        try
        {
            var tasks = await maintenanceProbe.ConfigureAwait(false);
            foreach (var task in tasks.Where(x => IsCriticalMaintenanceTask(x) && !x.Enabled).Take(12))
                issues.Add("Disabled maintenance task: " + task.Path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            unverifiable.Add("Naplánované údržby");
            LogService.Info("repair", "Read-only maintenance task inventory unavailable: " + ex.Message);
        }

        bool healthy = issues.Count == 0 && unverifiable.Count == 0;
        string actual = issues.Count > 0 ? string.Join(" • ", issues) :
            unverifiable.Count > 0 ? "Nepodařilo se ověřit: " + string.Join(" • ", unverifiable) :
            "Bez nalezeného driftu";
        string status = healthy ? "Clean" : issues.Count > 0 ? "Needs repair" : "Unknown";
        if (RustNativeCore.TryRepairClassifyScanStatus(issues.Count, unverifiable.Count, out int nativeStatus))
        {
            status = nativeStatus switch
            {
                RustNativeCore.RepairScanStatusClean => "Clean",
                RustNativeCore.RepairScanStatusNeedsRepair => "Needs repair",
                _ => "Unknown"
            };
        }
        return new("Škodlivé / zastaralé úpravy", status, healthy,
            healthy ? "Nebyl nalezen tweak, který by zbytečně omezoval výkon nebo síť." : actual,
            "Výchozí bezpečné hodnoty bez agresivních override", actual);
    }


    // The Windows Service Control Manager already has a trusted native wrapper.
    // Read back every change instead of relying on localized sc.exe output.


}
