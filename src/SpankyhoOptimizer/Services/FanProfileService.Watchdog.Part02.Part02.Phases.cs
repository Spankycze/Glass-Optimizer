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

    private static void WriteHealthStatusPhase(
        FanAgentHealthPublisher publisher,
        CpuTemperatureService.CpuTelemetrySample telemetry,
        int[]? rpms,
        FanProfile profile,
        string powerMode,
        bool gameActive,
        bool realIdle,
        double loadPercent,
        AiSmartRuntimeDecision ai,
        bool hidOk,
        DateTime? lastHidSuccessUtc,
        string? lastError,
        bool force = false)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            if (!force && !FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                    _lastHealthWriteUtc, now, TimeSpan.FromSeconds(5)))
                return;

            double? validTemp;
            double roundedLoad;
            if (!RustNativeCore.TryFanWatchdogSanitizeHealthTelemetry(
                    telemetry.Celsius, loadPercent, out validTemp, out roundedLoad))
            {
                validTemp = telemetry.Celsius is double measured &&
                    double.IsFinite(measured) && measured > 5 && measured < 150
                        ? measured : null;
                roundedLoad = double.IsFinite(loadPercent) && loadPercent is >= 0 and <= 100
                    ? Math.Round(loadPercent, 1) : -1;
            }
            string version = AgentAssemblyVersion;
            var health = new FanAgentHealth(
                now,
                Environment.ProcessId,
                version,
                hidOk && validTemp.HasValue,
                hidOk,
                lastHidSuccessUtc,
                lastError,
                validTemp,
                // The publisher clones this reusable four-channel buffer before queuing.
                rpms ?? Array.Empty<int>(),
                profile.CpuTempTargetEnabled,
                powerMode,
                gameActive,
                realIdle,
                roundedLoad,
                AiPowerTelemetryEvidencePolicy.HasUsablePower(telemetry.PackagePowerW)
                    ? telemetry.PackagePowerW : null,
                AiPowerTelemetryEvidencePolicy.HasUsableClock(telemetry.EffectiveClockMHz)
                    ? telemetry.EffectiveClockMHz : null,
                ai.Enabled,
                ai.Mode,
                ai.AnomalyScore,
                ai.Confidence,
                ai.PredictedTemp10s,
                ai.Prediction,
                ai.LearnedBaseline,
                ai.LastAction,
                ai.GamePhase);

            if (!publisher.Publish(health)) return;
            _lastHealthWriteUtc = now;
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan health status publish failed", ex);
        }
    }
}

