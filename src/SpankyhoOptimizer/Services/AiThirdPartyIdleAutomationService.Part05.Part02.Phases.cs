using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private async Task<bool> UpdateServiceFeedbackAsyncPhase(Owner owner, AiSystemSmoothnessHealth? telemetry, DateTime now, bool comparableIdle, CancellationToken token, string key)
    {
        if (owner.BaselineCpuPercent is double baselineCpu &&
            owner.BaselineRamMiB is double baselineRam &&
            comparableIdle && telemetry is { GameActive: false, State: "Normal" } &&
            IsTrustedResourceSample(
                telemetry.CpuLoadPercent, telemetry.FreeRamGiB) &&
            IsServiceActuallyStopped(owner.Id) &&
            AiThirdPartyIdlePolicy.MayAcceptFeedbackSample(
                owner.AppliedUtc, owner.LastFeedbackSampleUtc,
                telemetry.UpdatedUtc, now))
        {
            var sampled = owner with {
                FeedbackSamples = owner.FeedbackSamples + 1,
                SumCpuPercent = owner.SumCpuPercent + telemetry.CpuLoadPercent,
                SumRamMiB = owner.SumRamMiB + telemetry.FreeRamGiB * 1024,
                LastFeedbackSampleUtc = telemetry.UpdatedUtc,
                MinCpuPercent = Math.Min(owner.MinCpuPercent ?? telemetry.CpuLoadPercent,
                    telemetry.CpuLoadPercent),
                MaxCpuPercent = Math.Max(owner.MaxCpuPercent ?? telemetry.CpuLoadPercent,
                    telemetry.CpuLoadPercent),
                MinRamMiB = Math.Min(owner.MinRamMiB ?? telemetry.FreeRamGiB * 1024,
                    telemetry.FreeRamGiB * 1024),
                MaxRamMiB = Math.Max(owner.MaxRamMiB ?? telemetry.FreeRamGiB * 1024,
                    telemetry.FreeRamGiB * 1024)
            };
            _owned[key] = sampled;
            // Keep completed samples across both hosts and restarts so the
            // other host never awards artificial extra evidence.
            if (sampled.FeedbackSamples >= 3)
            {
                double avgCpu = sampled.SumCpuPercent / sampled.FeedbackSamples;
                double avgRam = sampled.SumRamMiB / sampled.FeedbackSamples;
                bool comparable = AiThirdPartyIdlePolicy.IsComparableObservedWindow(
                    sampled.FeedbackSamples, sampled.MinCpuPercent, sampled.MaxCpuPercent,
                    sampled.MinRamMiB, sampled.MaxRamMiB);
                bool positive = comparable && AiThirdPartyIdlePolicy.HasObservedPositiveTrend(
                    baselineCpu, baselineRam, avgCpu, avgRam, sampled.FeedbackSamples);
                string verdict = !comparable ? "inconclusive" :
                    positive ? "positive-system-trend" : "no-observed-gain";
                _feedback[key] = new FeedbackOutcome(now, verdict,
                    sampled.FeedbackSamples,
                    comparable ? Math.Round(baselineCpu - avgCpu, 2) : null,
                    comparable ? Math.Round(avgRam - baselineRam, 1) : null,
                    owner.AppKey);
                LogService.Info("ai-system",
                    $"AI_APP_IDLE_FEEDBACK app={owner.AppKey} verdict={_feedback[key].Verdict} " +
                    $"cpuDeltaPp={_feedback[key].CpuDropPercentPoints:0.00} " +
                    $"availableRamDeltaMiB={_feedback[key].AvailableRamGainMiB:0.0} " +
                    "samples=3 causalProof=false");
            }
            await PersistAsync(token).ConfigureAwait(false);
            return sampled.FeedbackSamples >= 3 &&
                   _feedback[key].Verdict is "no-observed-gain" or "inconclusive";
        }

        // If the telemetry cannot produce three distinct fresh readings,
        // restore without inventing any performance benefit; re-try only
        // after a cooling period, never immediately oscillate this service.
        if (now - owner.AppliedUtc >= TimeSpan.FromMinutes(12))
        {
            _feedback[key] = new FeedbackOutcome(now, "inconclusive",
                owner.FeedbackSamples, AppKey: owner.AppKey);
            await PersistAsync(token).ConfigureAwait(false);
            LogService.Info("ai-system",
                $"AI_APP_IDLE_FEEDBACK app={owner.AppKey} verdict=inconclusive " +
                $"samples={owner.FeedbackSamples} causalProof=false");
            return true;
        }
        return false;
    }
}
