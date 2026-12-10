using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class InterruptLatencyService
{

    public static async Task<NicAffinityExperimentResult> RunNicAffinityExperimentAsyncPhase(DeviceInterruptState device, CancellationToken token, bool mutated)
    {
        try
        {
            NetworkDiagnosticsService.Invalidate();
            var baseline = await NetworkDiagnosticsService.MeasureAsync(samples: 10, token: token).ConfigureAwait(false);
            if (baseline.Received == 0)
                throw new InvalidOperationException("ICMP baseline nemá odpovědi; affinity test nelze vyhodnotit.");

            var backup = CaptureAffinity(device.InstanceId);
            SaveBackup(backup);

            ApplySpreadMessagesPolicy(device.InstanceId);
            mutated = true;
            await RestartDeviceAsync(device.InstanceId, token).ConfigureAwait(false);
            await Task.Delay(1200, token).ConfigureAwait(false);

            NetworkDiagnosticsService.Invalidate();
            var trial = await NetworkDiagnosticsService.MeasureAsync(samples: 10, token: token).ConfigureAwait(false);
            if (trial.Received == 0)
                throw new InvalidOperationException("Po změně affinity NIC nemá ICMP odpovědi.");

            var evaluation = NicAbEvaluationPolicy.Evaluate(baseline, trial);
            double baselineScore = evaluation.BaselineScore;
            double trialScore = evaluation.TrialScore;
            bool improved = evaluation.Improved;

            if (!improved)
            {
                RestoreAffinityValues(backup);
                await RestartDeviceAsync(device.InstanceId, CancellationToken.None).ConfigureAwait(false);
                mutated = false;
                RemoveBackup(device.InstanceId);
            }

            string message = improved
                ? $"NIC affinity test lepší — Spread messages ponecháno. Score {baselineScore:0.0} → {trialScore:0.0}. Původní stav je uložen pro rollback."
                : $"NIC affinity test nebyl lepší — původní stav automaticky obnoven. Score {baselineScore:0.0} → {trialScore:0.0}.";

            LogService.Info("interrupt",
                $"NIC_AFFINITY_AB_TEST keptTrial={improved} baselineScore={baselineScore:0.00} trialScore={trialScore:0.00} instance={device.InstanceId}");
            return new NicAffinityExperimentResult(improved, baselineScore, trialScore, message);
        }
        catch
        {
            if (mutated)
            {
                try
                {
                    var backup = LoadBackups().FirstOrDefault(x =>
                        x.InstanceId.Equals(device.InstanceId, StringComparison.OrdinalIgnoreCase));
                    if (backup != null)
                    {
                        RestoreAffinityValues(backup);
                        await RestartDeviceAsync(device.InstanceId, CancellationToken.None).ConfigureAwait(false);
                        RemoveBackup(device.InstanceId);
                    }
                }
                catch (Exception rollbackEx)
                {
                    LogService.Error("interrupt", "NIC affinity experiment rollback failed", rollbackEx);
                }
            }
            throw;
        }
        finally
        {
            AffinityGate.Release();
            NetworkDiagnosticsService.Invalidate();
        }
    }
}
