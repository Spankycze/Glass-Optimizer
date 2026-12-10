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

    // A2 is observed ONLY after the normal six-hour auto-restore. Never
    // restart the service merely to manufacture a counterfactual reading.
    // Reuse FanAgent's cached health; at most three persisted samples.
    private async Task AdvancePassiveReferenceAsync(
        DateTime now, bool enabled, bool comparableIdle,
        AiSystemSmoothnessHealth? telemetry, CancellationToken token)
    {
        if (_references.Count == 0) return;
        // .NET 10 permits replacing/removing existing dictionary entries
        // during enumeration. No reference is added in this leased A2 pass;
        // avoid allocating a copied KeyValuePair[] on every measured tick.
        foreach (var (key, reference) in _references)
        {
            token.ThrowIfCancellationRequested();
            // If AI is switched off or the persisted clock
            // is invalid, abandon comparison without rewriting old evidence.
            if (!enabled ||
                reference.RestoredUtc.Kind != DateTimeKind.Utc ||
                reference.RestoredUtc > now)
            {
                _references.Remove(key);
                await PersistAsync(token).ConfigureAwait(false);
                continue;
            }

            if (reference.Samples >= 3)
            {
                // Recovery of a legacy/partially completed A2 trial must
                // not add a fourth sample (Samples is durably capped at 3).
                _feedback[key] = new FeedbackOutcome(now, "aba-inconclusive",
                    reference.Samples, AppKey: reference.AppKey);
                _references.Remove(key);
                await PersistAsync(token).ConfigureAwait(false);
                continue;
            }

            bool expired = now - reference.RestoredUtc >= TimeSpan.FromMinutes(12);
            bool sampleReady = !expired && comparableIdle &&
                telemetry is { GameActive: false, State: "Normal" } &&
                IsTrustedResourceSample(
                    telemetry.CpuLoadPercent, telemetry.FreeRamGiB) &&
                AiThirdPartyIdlePolicy.MayAcceptFeedbackSample(
                    reference.RestoredUtc, reference.LastSampleUtc,
                    telemetry.UpdatedUtc, now);
            if (sampleReady)
            {
                // A stopped helper is not a valid running-service reference.
                bool actuallyRestored = false;
                try
                {
                    using var helper = new ServiceController(reference.Id);
                    actuallyRestored = helper.Status == ServiceControllerStatus.Running;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Unknown reference state is inconclusive, never positive.
                }
                if (!actuallyRestored)
                {
                    _feedback[key] = new FeedbackOutcome(now, "aba-inconclusive",
                        reference.Samples, AppKey: reference.AppKey);
                    _references.Remove(key);
                    await PersistAsync(token).ConfigureAwait(false);
                    continue;
                }

                double cpu = telemetry!.CpuLoadPercent;
                double ram = telemetry.FreeRamGiB * 1024;
                var sampled = reference with
                {
                    Samples = reference.Samples + 1,
                    CpuSum = reference.CpuSum + cpu,
                    RamSum = reference.RamSum + ram,
                    LastSampleUtc = telemetry.UpdatedUtc,
                    MinCpu = Math.Min(reference.MinCpu ?? cpu, cpu),
                    MaxCpu = Math.Max(reference.MaxCpu ?? cpu, cpu),
                    MinRamMiB = Math.Min(reference.MinRamMiB ?? ram, ram),
                    MaxRamMiB = Math.Max(reference.MaxRamMiB ?? ram, ram)
                };
                _references[key] = sampled;
                if (sampled.Samples == 3)
                {
                    double refCpu = sampled.CpuSum / sampled.Samples;
                    double refRam = sampled.RamSum / sampled.Samples;
                    bool matched = AiThirdPartyIdlePolicy.HasMatchedAbaTrend(
                        sampled.BaselineCpu, sampled.BaselineRamMiB,
                        sampled.CandidateCpu, sampled.CandidateRamMiB,
                        refCpu, refRam, sampled.Samples,
                        sampled.MinCpu, sampled.MaxCpu,
                        sampled.MinRamMiB, sampled.MaxRamMiB);
                    string verdict = matched
                        ? "aba-matched-system-trend" : "aba-unconfirmed";
                    _feedback[key] = new FeedbackOutcome(now, verdict, sampled.Samples,
                        matched ? Math.Round(refCpu - sampled.CandidateCpu, 2) : null,
                        matched ? Math.Round(sampled.CandidateRamMiB - refRam, 1) : null,
                        sampled.AppKey);
                    _references.Remove(key);
                    LogService.Info("ai-system",
                        $"AI_APP_IDLE_ABA_REFERENCE_COMPLETE app={sampled.AppKey} " +
                        $"verdict={verdict} samples={sampled.Samples} causalProof=false");
                }
                await PersistAsync(token).ConfigureAwait(false);
            }
            else if (expired)
            {
                _feedback[key] = new FeedbackOutcome(now, "aba-inconclusive",
                    reference.Samples, AppKey: reference.AppKey);
                _references.Remove(key);
                await PersistAsync(token).ConfigureAwait(false);
                LogService.Info("ai-system",
                    $"AI_APP_IDLE_ABA_REFERENCE_TIMEOUT app={reference.AppKey} " +
                    $"samples={reference.Samples} causalProof=false");
            }
        }
    }


}
