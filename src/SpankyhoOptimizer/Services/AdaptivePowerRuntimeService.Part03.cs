using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private async Task<ProcessLoadSample?> TickProcessSampleAsync(CancellationToken token, (nint Handle, int ProcessId) foregroundIdentity, int foregroundPidNow, bool reuseProcessSnapshot)
    {
    ProcessLoadSample processSample;
    if (reuseProcessSnapshot)
    {
        _processSnapshotCacheReuses++;
        processSample = _cachedProcessSample;
    }
    else
    {
        processSample = await Task.Run(() => SampleProcessLoad(token, foregroundPidNow), token).ConfigureAwait(false);
        // Do not classify or tune power from a mixed snapshot when the
        // user changes the foreground WHILE native enumeration runs.
        // The next FanAgent tick will rescan, even if the PID is reused.
        if (!AiAdaptiveProcessScanPolicy.SameForegroundDuringScan(
                foregroundIdentity, ForegroundProcessProbe.GetWindowIdentity()))
        {
            _lastSampledForegroundHwnd = 0;
            WorkloadClass = AiWorkloadClass.Unknown;
        return null;
        }
        _lastSampledForegroundHwnd = foregroundIdentity.Handle;
    }
        return processSample;
    }

    private (bool, double, double, AiWorkloadClass, bool, AiWorkloadClass) TickLoadAndWorkload(CpuTemperatureService.CpuTelemetrySample telemetry, bool userInputIdle, bool reuseProcessSnapshot, ProcessLoadSample processSample, bool previousCpuLoadKnown)
    {
    // Cold/resumed CPU counters cannot inherit the old workload votes/EMA.
    // If BOTH hardware and native CPU evidence are unavailable, do not
    // manufacture an idle 0% sample or authorize any new EPP decision.
    if (_lastProcessSampleUtc == default)
    {
        _loadInitialized = false;
        _workloadStabilizer.ResetEvidence();
    }
    bool cpuLoadKnown = AiCpuLoadSelectionPolicy.TrySelect(
        telemetry.LoadPercent, processSample.TotalPercent,
        processSample.HasRepresentativeCpuCoverage, out double rawLoad,
        out AiCpuLoadSource currentSource);
    if (cpuLoadKnown)
    {
        _smoothedLoad = AiCpuLoadSelectionPolicy.Smooth(
            _smoothedLoad, rawLoad, _loadInitialized,
            _lastCpuLoadSource, currentSource);
        _loadInitialized = true;
    }
    else
    {
        _loadInitialized = false;
        _workloadStabilizer.ResetEvidence();
    }
    _lastCpuLoadSource = currentSource;
    double load = cpuLoadKnown ? Math.Clamp(_smoothedLoad, 0, 100) : double.NaN;
    // Reused snapshots keep the same top-process label; avoid formatting it again.
    if (RustNativeCore.TryAdaptivePowerClassifyBlocker(
            cpuLoadKnown,
            string.IsNullOrWhiteSpace(processSample.TopProcess),
            reuseProcessSnapshot,
            previousCpuLoadKnown,
            out int blockerKind))
    {
        if (blockerKind == RustNativeCore.AdaptiveBlockerCpuEvidenceUnavailable)
            _lastBlocker = "CPU evidence unavailable";
        else if (blockerKind == RustNativeCore.AdaptiveBlockerNone)
            _lastBlocker = "none";
        else if (blockerKind == RustNativeCore.AdaptiveBlockerFormatTopProcess)
            _lastBlocker = $"{processSample.TopProcess} {processSample.TopPercent:0.0}%";
    }
    else if (!cpuLoadKnown) _lastBlocker = "CPU evidence unavailable";
    else if (string.IsNullOrWhiteSpace(processSample.TopProcess)) _lastBlocker = "none";
    else if (!reuseProcessSnapshot || !previousCpuLoadKnown)
        _lastBlocker = $"{processSample.TopProcess} {processSample.TopPercent:0.0}%";

    // Per-process CPU totals are a lower bound when the hardware CPU
    // provider fails. Never infer power-saving IDLE from that estimate.
    bool hardwareCpuTrusted = telemetry.LoadPercent is double hardwareCpu &&
        AiCpuLoadSelectionPolicy.IsValid(hardwareCpu);
    bool realIdle = hardwareCpuTrusted && cpuLoadKnown &&
        AiAdaptiveIdleAdmissionPolicy.IsRealIdle(load, userInputIdle);

    AiWorkloadClass observedWorkload = cpuLoadKnown
        ? AiWorkloadContextPolicy.Classify(
            processSample.GameActive,
            realIdle,
            processSample.ForegroundProcess,
            processSample.TopProcess,
            processSample.TopPercent,
            load)
        : AiWorkloadClass.Unknown;
    AiWorkloadClass workload = cpuLoadKnown
        ? _workloadStabilizer.UpdateDistinct(observedWorkload, _lastProcessSampleUtc)
        : AiWorkloadClass.Unknown;

    GameActive = processSample.GameActive;
    RealIdle = realIdle;
    // Fan control still receives last finite CPU load on an outage;
    // dependent optimization guards get an explicit unknown-evidence flag.
    if (cpuLoadKnown)
        LoadPercent = load;
    CpuLoadKnown = cpuLoadKnown;
    WorkloadClass = workload;
        return (cpuLoadKnown, load, rawLoad, workload, realIdle, observedWorkload);
    }

    private async Task<bool> TickPowerGateAsync(CancellationToken token)
    {
    var runtimeConfig = AiRuntimeScopePolicy.Sanitize(AiSystemResourceManagerService.LoadConfig());
    CurrentAiConfig = runtimeConfig;
    bool powerManaged = runtimeConfig.Enabled && runtimeConfig.PowerPlanEnabled;
    if (!powerManaged)
    {
        // Restore immediately on AI-off, then verify periodically instead
        // of re-reading the ownership JSON on every fan safety tick.
        DateTime nowUtc = DateTime.UtcNow;
        if (ShouldRunDisabledPowerRestore(nowUtc, _lastDisabledRestoreUtc, _wasPowerManaged))
        {
            await RestoreAllAiSettingsAsync(token).ConfigureAwait(false);
            _lastDisabledRestoreUtc = nowUtc; // failures retry on next tick
        }
        _wasPowerManaged = false;
        // Disabled power automation must not retain or accumulate pending
        // mode votes that could influence a later user-enabled session.
        _performanceVotes = 0;
        _idleVotes = 0;
        _exitPerformanceVotes = 0;
        _thermalGuardVotes = 0;
        _mode = RuntimeMode.Unknown;
        _lastApplyStamp = 0;
        _lastModeTransitionUtc = DateTime.MinValue;
        _lastModeTransitionStamp = 0;
        _lastIdleExitUtc = DateTime.MinValue;
        _lastBaseHealStamp = 0;
    }
    else
    {
        _wasPowerManaged = true;
        _lastDisabledRestoreUtc = DateTime.MinValue;
    }
        return powerManaged;
    }
}

