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

    private static async Task<bool> EvaluateBadTweaksNativePhaseAsync(CancellationToken token, List<string> issues, List<string> unverifiable, Task<string> compressionProbe, BadTweaksRegistry registry, int responsiveness, bool hasHung, bool hasWaitApp, bool hasWaitSvc, int splitRaw, int ramKb, int splitIntValue, bool memoryProbeOk, int hung, int waitApp, int waitSvc, bool hasSplitInt, RustNativeCore.RepairBadTweaksInput nativeInput)
    {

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
            return true;
        }
        return false;
    }

    private static async Task EvaluateBadTweaksManagedPhaseAsync(CancellationToken token, List<string> issues, List<string> unverifiable, Task<string> compressionProbe, BadTweaksRegistry registry, int responsiveness, bool hasHung, bool hasWaitApp, bool hasWaitSvc, int splitRaw, int ramKb, int splitIntValue, bool memoryProbeOk, int hung, int waitApp, int waitSvc, bool hasSplitInt, RustNativeCore.RepairBadTweaksInput nativeInput)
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
}
