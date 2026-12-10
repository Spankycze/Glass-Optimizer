using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{
    private static async Task HandleTrayActionAsync(FanTrayAction action, CancellationToken token)
    {
        FanProfile current = Load();

        if (action == FanTrayAction.ToggleAuto65)
        {
            bool enabled = !current.CpuTempTargetEnabled;
            Save(current with
            {
                CpuTempTargetEnabled = enabled,
                CpuTempTargetC = 65,
                MotherboardPwm = false,
                AutoCurveEnabled = false,
                ChannelCurveEnabled = new[] { false, false, false, false }
            });
            if (enabled)
                LianLiSlInfinityService.SetAllFanRpm(1620);
            return;
        }

        int rpm = action switch
        {
            FanTrayAction.Set700 => 700,
            FanTrayAction.Set1100 => 1100,
            FanTrayAction.Set1620 => 1620,
            FanTrayAction.Set2100 => 2100,
            _ => 0
        };

        if (rpm > 0)
        {
            Save(current with
            {
                TargetRpm = rpm,
                CpuTempTargetEnabled = false,
                AutoCurveEnabled = false,
                ChannelCurveEnabled = new[] { false, false, false, false },
                MotherboardPwm = false
            });
            LianLiSlInfinityService.SetAllFanRpm(rpm);
            return;
        }

        if (action == FanTrayAction.OpenFans)
        {
            string exe = ResolveMainAppPath();
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                _ = ProcessRunner.StartDetached(
                    exe,
                    useShellExecute: true);
            }
        }

        await Task.CompletedTask;
        token.ThrowIfCancellationRequested();
    }

    public static async Task ApplySavedProfileAsync(CancellationToken token = default)
    {
        FanProfile profile = Load();

        await ApplySavedProfileAsyncPhase(token, profile);
    }

    private static string BuildTrayTooltip(
        CpuTemperatureService.CpuTelemetrySample telemetry,
        int[]? rpms,
        string powerMode,
        bool auto65,
        bool gameActive,
        AiSmartRuntimeDecision ai)
    {
        string cpu = telemetry.Celsius is double c ? $"{c:0}°C" : "—°C";
        string fanText;

        fanText = FanRpmTooltipPolicy.FormatFirstFour(rpms);

        string mode = auto65 ? "AUTO65" : powerMode;
        if (gameActive)
            mode += " • DIABLO PERF";
        if (ai.Enabled)
            mode += ai.AnomalyScore >= 55 ? $" • AI {ai.AnomalyScore:0}" : " • AI AUTO";
        return $"CPU {cpu} • {fanText} • {mode}";
    }

    // Same-host measured allocation cost of building tooltip strings on each
    // one-second agent tick vs only on due/safety-transition ticks.
    internal static string RunTrayCompositionBenchmark()
    {
        var telemetry = new CpuTemperatureService.CpuTelemetrySample(
            56, "fixture", "CPU", 15, 3800, 65);
        var ai = new AiSmartRuntimeDecision(
            false, "OFF", "None", 0, 0, 0,
            "smoke", "n=0", "none", 0, false, false);
        int[] rpms = { 1620, 1620, 1620, 1620 };
        const int iterations = 120;
        string latest = string.Empty;
        for (int i = 0; i < 20; i++)
            latest = BuildTrayTooltip(telemetry, rpms, "Balanced", true, false, ai);
        long baselineStart = GC.GetAllocatedBytesForCurrentThread();
        long clock = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            rpms[0] = 1600 + i;
            latest = BuildTrayTooltip(telemetry, rpms, "Balanced", true, false, ai);
        }
        double baselineMs = System.Diagnostics.Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long baselineAllocated = GC.GetAllocatedBytesForCurrentThread() - baselineStart;
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        DateTime lastUpdated = DateTime.MinValue;
        bool hasPublished = false;
        int rendered = 0;
        long throttledStart = GC.GetAllocatedBytesForCurrentThread();
        clock = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
        {
            DateTime now = start.AddSeconds(i);
            if (!FanTrayIconService.NeedsTooltipCompose(
                    hasPublished, FanTrayState.Ok, FanTrayState.Ok, now - lastUpdated))
                continue;
            rpms[0] = 1600 + i;
            latest = BuildTrayTooltip(telemetry, rpms, "Balanced", true, false, ai);
            lastUpdated = now;
            hasPublished = true;
            rendered++;
        }
        double throttledMs = System.Diagnostics.Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long throttledAllocated = GC.GetAllocatedBytesForCurrentThread() - throttledStart;
        if (rendered != 24 || baselineAllocated <= throttledAllocated ||
            string.IsNullOrWhiteSpace(latest))
            throw new InvalidOperationException("Fan tooltip composition allocation budget failed.");
        return $"FAN_TRAY_FORMAT_BENCH_OK ticks={iterations} originalFormats={iterations} " +
            $"throttledFormats={rendered} originalMs={baselineMs:F3} throttledMs={throttledMs:F3} " +
            $"originalAllocatedB={baselineAllocated} throttledAllocatedB={throttledAllocated}";
    }


}