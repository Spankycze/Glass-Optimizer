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

    private async Task<(bool Handled, ProcessLoadSample? Sample, bool PreviousCpuLoadKnown, bool UserInputIdle, bool ReuseProcessSnapshot)> TickSamplePhaseAsync(CpuTemperatureService.CpuTelemetrySample telemetry, CancellationToken token)
    {
        CurrentStatus = null; // never forward an old snapshot after a failed tick
        bool previousCpuLoadKnown = CpuLoadKnown;
        CpuLoadKnown = false;
        CurrentAiConfig = null;
        // Read the active PID once per tick (cheap native call). During a
        // verified idle/background interval we can reuse a recent process
        // snapshot; any foreground switch or fresh CPU spike immediately
        // restores the normal two-second scan cadence.
        DateTime snapshotNow = DateTime.UtcNow;
        // User input, not a boosted Ryzen CPU clock, distinguishes unattended
        // operation. Capture once for BOTH the adaptive process scan and the
        // RealIdle decision, avoiding contradictory evidence in one tick.
        bool userInputIdle = ForegroundProcessProbe.IsUserInputIdleFor(
            TimeSpan.FromSeconds(60));
        TimeSpan scanInterval = AiAdaptiveProcessScanPolicy.Interval(
            WorkloadClass, GameActive, telemetry.LoadPercent,
            WorkloadClass == AiWorkloadClass.Idle && userInputIdle);
        var foregroundIdentity = ForegroundProcessProbe.GetWindowIdentity();
        int foregroundPidNow = foregroundIdentity.ProcessId;
        bool reuseProcessSnapshot = AiAdaptiveProcessScanPolicy.CanReuse(
            _lastProcessSampleUtc, snapshotNow, scanInterval,
            _cachedProcessSample.ForegroundProcessId, foregroundPidNow,
            _lastSampledForegroundHwnd, foregroundIdentity.Handle);
        var processSample = await TickProcessSampleAsync(token, foregroundIdentity, foregroundPidNow, reuseProcessSnapshot);
        if (processSample == null) return (true, null, previousCpuLoadKnown, userInputIdle, reuseProcessSnapshot);
        return (false, processSample, previousCpuLoadKnown, userInputIdle, reuseProcessSnapshot);
    }

    private async Task<(bool Handled, double Load, double RawLoad, AiWorkloadClass Workload, bool RealIdle, AiWorkloadClass ObservedWorkload, (int Epp, int Boost) CurrentValues, string StatusModeText)> TickLoadPhaseAsync(
        CpuTemperatureService.CpuTelemetrySample telemetry, bool aiSmartEnabled, AiSmartRuntimeDecision aiDecision,
        CancellationToken token, ProcessLoadSample processSample, bool previousCpuLoadKnown, bool userInputIdle, bool reuseProcessSnapshot)
    {
        (var cpuLoadKnown, var load, var rawLoad, var workload, var realIdle, var observedWorkload) = TickLoadAndWorkload(telemetry, userInputIdle, reuseProcessSnapshot, processSample, previousCpuLoadKnown);
        var powerManaged = await TickPowerGateAsync(token).ConfigureAwait(false);

        // AI-off restores owned Windows settings even during telemetry outage.
        // Only defer NEW automatic optimization decisions, never that rollback.
        if (!cpuLoadKnown)
            return (true, load, rawLoad, workload, realIdle, observedWorkload, default, string.Empty);

        RuntimeMode desired = powerManaged
            ? ChooseMode(
                load,
                rawLoad,
                realIdle,
                userInputIdle,
                processSample.GameActive,
                aiSmartEnabled,
                aiDecision,
                telemetry.PackagePowerW,
                telemetry.EffectiveClockMHz,
                workload)
            : RuntimeMode.Unknown;
        (var planActive, var tunerGuid, var tunerPlanActive, var schemeMayHaveChanged, var transitionBoostKnown, var transitionBoost, var actualTunerEpp, var tunerEppKnown, var learnedEpp, var shouldEnterTransition, var modeChangingGate) = await TickEppTunerAsync(telemetry, aiSmartEnabled, token, processSample, load, realIdle, powerManaged, desired).ConfigureAwait(false);
        (load, schemeMayHaveChanged, transitionBoostKnown, transitionBoost) = await TickTransitionAndHealAsync(token, processSample, load, rawLoad, powerManaged, desired, tunerGuid, tunerPlanActive, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, actualTunerEpp, tunerEppKnown, learnedEpp, shouldEnterTransition, modeChangingGate).ConfigureAwait(false);
        (var currentValues, var statusModeText) = TickStatusReads(planActive, powerManaged, tunerGuid, schemeMayHaveChanged, transitionBoostKnown, transitionBoost, actualTunerEpp, tunerEppKnown);
        return (false, load, rawLoad, workload, realIdle, observedWorkload, currentValues, statusModeText);
    }

    private void TickPublishPhase(
        ProcessLoadSample processSample, CpuTemperatureService.CpuTelemetrySample telemetry, int[]? fanRpms, bool auto65Enabled,
        double load, double rawLoad, AiWorkloadClass workload, bool realIdle, AiWorkloadClass observedWorkload,
        (int Epp, int Boost) currentValues, string statusModeText)
    {
        var currentStatus = TickPublishStatusPhase(processSample, telemetry, load, realIdle, workload, currentValues, statusModeText);
        CurrentStatus = currentStatus;
        MaybeWriteStatus(currentStatus);

        TickPublishLogPhase(telemetry, load, rawLoad, workload, realIdle, observedWorkload, auto65Enabled, fanRpms);
    }
}

