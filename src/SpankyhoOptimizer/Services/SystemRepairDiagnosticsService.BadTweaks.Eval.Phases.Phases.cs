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

    private static async Task EvaluateBadTweaksManagedPhaseAsyncPhase(CancellationToken token, List<string> issues, List<string> unverifiable, Task<string> compressionProbe, BadTweaksRegistry registry, bool hasWaitSvc, int splitRaw, int ramKb, int splitIntValue, bool memoryProbeOk, int waitSvc, bool hasSplitInt, RustNativeCore.RepairBadTweaksInput nativeInput)
    {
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
