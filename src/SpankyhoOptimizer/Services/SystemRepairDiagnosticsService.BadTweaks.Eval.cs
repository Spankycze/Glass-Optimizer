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

    private static async Task EvaluateBadTweaksAsync(CancellationToken token, List<string> issues, List<string> unverifiable, Task<string> compressionProbe, BadTweaksRegistry registry, int responsiveness, bool hasHung, bool hasWaitApp, bool hasWaitSvc, int splitRaw, int ramKb, int splitIntValue, bool memoryProbeOk, int hung, int waitApp, int waitSvc, bool hasSplitInt)
    {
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
        if (!await EvaluateBadTweaksNativePhaseAsync(token, issues, unverifiable, compressionProbe, registry, responsiveness, hasHung, hasWaitApp, hasWaitSvc, splitRaw, ramKb, splitIntValue, memoryProbeOk, hung, waitApp, waitSvc, hasSplitInt, nativeInput))
            await EvaluateBadTweaksManagedPhaseAsync(token, issues, unverifiable, compressionProbe, registry, responsiveness, hasHung, hasWaitApp, hasWaitSvc, splitRaw, ramKb, splitIntValue, memoryProbeOk, hung, waitApp, waitSvc, hasSplitInt, nativeInput);
    }

    private static async Task ReadBadTweaksFinalStatesAsync(CancellationToken token, List<string> issues, List<string> unverifiable, Task<NetworkTransitionState> transitionProbe, Task<IReadOnlyList<TaskInfo>> maintenanceProbe)
    {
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
    }
}

