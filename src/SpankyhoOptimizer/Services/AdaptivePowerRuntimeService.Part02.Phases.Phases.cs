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

    private AdaptivePowerRuntimeStatus TickPublishStatusPhase(ProcessLoadSample processSample, CpuTemperatureService.CpuTelemetrySample telemetry, double load, bool realIdle, AiWorkloadClass workload, (int Epp, int Boost) currentValues, string statusModeText)
    {
        var currentStatus = new AdaptivePowerRuntimeStatus(
            DateTime.UtcNow,
            statusModeText,
            Math.Round(load, 1),
            _lastBlocker,
            telemetry.Celsius,
            telemetry.EffectiveClockMHz,
            telemetry.PackagePowerW,
            realIdle,
            processSample.GameActive,
            currentValues.Epp,
            currentValues.Boost,
            workload.ToString(),
            _eppTuner.StatusText,
            processSample.TopProcess,
            Math.Round(processSample.TopPercent, 2),
            processSample.ForegroundProcess,
            processSample.OneDriveCpuPercent,
            processSample.DropboxCpuPercent,
            processSample.OneDriveInstanceCount,
            processSample.DropboxInstanceCount,
            processSample.SearchIndexerCpuPercent,
            processSample.SearchProtocolHostCpuPercent,
            processSample.SearchFilterHostCpuPercent,
            processSample.SearchIndexerInstanceCount,
            processSample.SearchProtocolHostInstanceCount,
            processSample.SearchFilterHostInstanceCount,
            processSample.ForegroundProcessId,
            processSample.OneDriveProcessId,
            processSample.DropboxProcessId,
            processSample.SearchIndexerProcessId,
            processSample.SearchProtocolHostProcessId,
            processSample.SearchFilterHostProcessId,
            processSample.OneDriveWorkingSetMiB,
            processSample.DropboxWorkingSetMiB,
            processSample.SearchIndexerWorkingSetMiB,
            processSample.SearchProtocolHostWorkingSetMiB,
            processSample.SearchFilterHostWorkingSetMiB,
            processSample.WorkingSetObservedUtc,
            _lastSamplerSummary, _lastProcessSampleUtc,
            _lastSampledForegroundHwnd.ToInt64(),
            _verifiedPowerSettingTransitions, _deferredOrdinaryTransitions,
            _eppTuner.OpportunityStatus,
            processSample.QBittorrentCpuPercent,
            processSample.QBittorrentInstanceCount,
            processSample.QBittorrentProcessId,
            processSample.QBittorrentWorkingSetMiB);
        return currentStatus;
    }

    private void TickPublishLogPhase(CpuTemperatureService.CpuTelemetrySample telemetry, double load, double rawLoad, AiWorkloadClass workload, bool realIdle, AiWorkloadClass observedWorkload, bool auto65Enabled, int[]? fanRpms)
    {
        // One wall-clock read governs both throttled log paths for this tick.
        DateTime logNowUtc = DateTime.UtcNow;
        bool shouldLogDiagnostics = RustNativeCore.TryAdaptivePowerShouldLogRuntimeDiagnostics(
            LogService.PerformanceDiagnosticsEnabled,
            logNowUtc - _lastLogUtc,
            out bool nativeLogDiag)
            ? nativeLogDiag
            : LogService.PerformanceDiagnosticsEnabled &&
              logNowUtc - _lastLogUtc > TimeSpan.FromSeconds(30);
        if (shouldLogDiagnostics)
        {
            LogService.Info(
                "hardware",
                $"CPU_RUNTIME temp={telemetry.Celsius:0.0}C load={load:0.0}% raw={rawLoad:0.0}% clock={telemetry.EffectiveClockMHz:0}MHz power={telemetry.PackagePowerW:0.0}W realIdle={realIdle} workload={workload} observed={observedWorkload} mode={_mode} blocker={_lastBlocker}");
            _lastLogUtc = logNowUtc;
        }

        if (RustNativeCore.TryAdaptivePowerEvaluateCoolingLimit(
                auto65Enabled, telemetry.Celsius, fanRpms,
                logNowUtc - _lastCoolingLimitLogUtc,
                out bool nativeCoolingLimit, out int nativeMaxFan))
        {
            if (nativeCoolingLimit && telemetry.Celsius is double temp)
            {
                LogService.Info("lianli",
                    $"AUTO65_COOLING_LIMIT temp={temp:0.0}C maxFan={nativeMaxFan}rpm cpuPerfUncapped=true");
                _lastCoolingLimitLogUtc = logNowUtc;
            }
        }
        else if (auto65Enabled &&
            telemetry.Celsius is double temp &&
            temp >= 68 &&
            fanRpms != null &&
            logNowUtc - _lastCoolingLimitLogUtc > TimeSpan.FromMinutes(2))
        {
            int maxFan = 0;
            foreach (int rpm in fanRpms) maxFan = Math.Max(maxFan, rpm);
            if (maxFan >= 1850)
            {
                LogService.Info("lianli",
                    $"AUTO65_COOLING_LIMIT temp={temp:0.0}C maxFan={maxFan}rpm cpuPerfUncapped=true");
                _lastCoolingLimitLogUtc = logNowUtc;
            }
        }
    }
}

