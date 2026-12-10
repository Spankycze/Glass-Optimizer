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
    private static bool IsHeartbeatFresh(TimeSpan maxAge)
    {
        try
        {
            if (!File.Exists(HeartbeatPath))
                return false;

            DateTime last = File.GetLastWriteTimeUtc(HeartbeatPath);
            DateTime nowUtc = DateTime.UtcNow;
            if (!FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(last, nowUtc, maxAge))
                return false;

            // A malformed, oversized or stale embedded timestamp is not
            // evidence of a live agent, even when the file metadata is fresh.
            if (!TryReadHeartbeatPid(HeartbeatPath, out int pid, out DateTime reportedUtc) ||
                !IsHeartbeatEvidenceFresh(last, reportedUtc, nowUtc, maxAge))
                return false;

            using Process process = Process.GetProcessById(pid);
            if (process.HasExited ||
                !FanWatchdogLoopPolicy.MatchesHeartbeatProcessStart(
                    process.StartTime.ToUniversalTime(), reportedUtc))
                return false;

            string processName = process.ProcessName;
            if (RustNativeCore.TryFanWatchdogIsAllowedAgentProcessName(processName, out bool allowed))
                return allowed;
            return processName.Equals("SpankyhoOptimizer.RuntimeHost", StringComparison.OrdinalIgnoreCase) ||
                   processName.Equals("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static async Task RunWatchdogAsync(CancellationToken token = default)
    {
        if (!LianLiSlInfinityService.Detect().Present)
        {
            StartAiAgentIfNeeded();
            return;
        }

        try
        {
            string currentVersion = typeof(FanProfileService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            // Invalid version metadata is not a trusted update signal.
            // The ordinary heartbeat fallback still protects fan liveness.
            bool versionTrusted = TryReadAgentVersion(AgentVersionPath,
                out string runningVersion);
            bool needsUpdate = versionTrusted &&
                FanAgentVersionPolicy.ShouldRequestUpdate(currentVersion, runningVersion);

            if (needsUpdate)
                EnsureAgentUpdated();
            else if (IsHeartbeatFresh(TimeSpan.FromSeconds(30)))
                return;

            LogService.Info("lianli", needsUpdate
                ? $"FAN_WATCHDOG update required old={runningVersion} new={currentVersion}"
                : "FAN_WATCHDOG stale heartbeat -> starting agent");
            StartAgentIfNeeded();
            await Task.Delay(1200, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan watchdog failed", ex);
        }
    }

    private static void WriteHeartbeat(bool force = false)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            if (!force && !FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                    _lastHeartbeatWriteUtc, now, TimeSpan.FromSeconds(10)))
                return;

            if (!string.IsNullOrWhiteSpace(HeartbeatDirectory))
                Directory.CreateDirectory(HeartbeatDirectory);

            // Same cross-process reader as the health file: the GUI polls this
            // heartbeat, so use the shared atomic writer with its bounded retry.
            AtomicFileService.WriteText(HeartbeatPath, $"{Environment.ProcessId}|{now:O}");
            _lastHeartbeatWriteUtc = now;
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan heartbeat write failed", ex);
        }
    }

    private static void WriteHealthStatus(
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

    private static void MarkAgentVersionRunning()
    {
        try
        {
            string? directory = Path.GetDirectoryName(AgentVersionPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            string version = typeof(FanProfileService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            File.WriteAllText(AgentVersionPath, version);
            try { File.Delete(AgentRestartRequestPath); } catch { }
            LogService.Info("lianli", $"FAN_AGENT_VERSION_RUNNING version={version}");
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan agent version marker failed", ex);
        }
    }

    private static bool HasUpdateRestartRequest() =>
        FanAgentRestartPolicy.TryConsumeRestartRequest(
            AgentRestartRequestPath, ReportRestartRequestReadError);

    private static void ReportRestartRequestReadError(Exception ex)
    {
        DateTime now = DateTime.UtcNow;
        if (!FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                _lastRestartRequestReadErrorUtc, now, TimeSpan.FromMinutes(1))) return;
        _lastRestartRequestReadErrorUtc = now;
        LogService.Error("lianli", "Fan agent restart request cannot be consumed; keeping current agent running", ex);
    }

    public static async Task RunAgentAsync(CancellationToken token = default)
        => await RunAgentCoreAsync(aiOnly: false, token).ConfigureAwait(false);

    public static async Task RunAiAgentAsync(CancellationToken token = default)
        => await RunAgentCoreAsync(aiOnly: true, token).ConfigureAwait(false);
}
