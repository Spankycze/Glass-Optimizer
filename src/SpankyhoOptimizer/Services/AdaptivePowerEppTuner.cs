using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Bounded A/B/A learning of BALANCED-mode EPP on the existing Spankyho plan ONLY.
// No new service, timer, shell command, power scheme or reboot-only registry tweak.
internal sealed partial class AdaptivePowerEppTuner
{
    internal const int ReferenceEpp = 20;
    internal const int CandidateEpp = 12;
    private const string LeaseOwner = "power-epp-aba";
    private static readonly TimeSpan TrialLimit = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan SampleGap = TimeSpan.FromSeconds(5);
    private readonly AiSystemPerformanceProbe _probe = new();
    private readonly List<AiSystemPerformanceSample> _baseline = new();
    private readonly List<AiSystemPerformanceSample> _candidate = new();
    private readonly List<AiSystemPerformanceSample> _reference = new();
    private string _phase = "";
    private long _trialStartStamp;
    private long _lastSampleStamp;
    private int _invalidSamples;
    private int _phaseWindowRetries;
    private int _trialWindowRetries;
    private AiSystemPerformanceSample? _preflightFirst;
    private long _preflightFirstStamp;
    private long _preflightNextStamp;
    private string _plan = "";
    private string _currentPlan = "";
    private bool _loaded;
    private string _opportunityStatus = "EPP učení: zatím nevyhodnoceno";
    internal string OpportunityStatus => _opportunityStatus;
    private SavedState _saved = new("", 0, ReferenceEpp, DateTime.MinValue, "");
    private static string StorePath => Path.Combine(LogService.Root, "ai-verified-epp.json");

    // A measured EPP gain is tied to the CPU that produced the evidence.
    // Older five-field JSON loads with an empty identity but is not approved.
    private sealed record SavedState(
        string Plan, int WindowsBuild, int Epp, DateTime CheckedUtc,
        string Evidence, string CpuIdentity = "");

    private static string CurrentCpuIdentity =>
        PerformanceProfilesService.GetCpuName().Trim().ToUpperInvariant() + "|" +
        Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture);

    public async Task<int> TickAsync(
        bool enabled, bool balancedMode, bool gameActive, bool realIdle,
        double cpuPercent, double? temperatureC, string? plan,
        int activeEpp, CancellationToken token, bool stableBalancedMode = true)
    {
        if (EvaluateEppTunerGuards(enabled, balancedMode, gameActive, realIdle, cpuPercent, temperatureC, plan, stableBalancedMode) is int earlyEpp) return earlyEpp;
        if (await TryAdvanceEppPhaseAsync(plan, activeEpp, token) is int earlyEpp2) return earlyEpp2;
        long monotonicNow = Stopwatch.GetTimestamp();
        if (!string.Equals(plan, _plan, StringComparison.OrdinalIgnoreCase) ||
            IsTrialTimeout(_trialStartStamp, monotonicNow, Stopwatch.Frequency) ||
            !AiPerformanceExperimentCoordinator.TryAcquire(LeaseOwner))
        {
            AbortTrial("plan changed, trial timed out or lease lost");
            return ReferenceEpp;
        }

        int targetEpp = _phase == "B" ? CandidateEpp : ReferenceEpp;
        if (activeEpp != targetEpp) return targetEpp; // Apply first, sample next tick.
        if (!IsSampleDue(_lastSampleStamp, monotonicNow, Stopwatch.Frequency))
            return targetEpp;

        try
        {
            var sample = await _probe.SampleAsync(token).ConfigureAwait(false);
            _lastSampleStamp = Stopwatch.GetTimestamp();
            // Contention is not failed telemetry: retry later while preserving
            // the trial's original timeout and all evidence requirements.
            if (IsSamplerBusy(sample)) return targetEpp;
            if (AiSystemPerformancePolicy.SampleBlocker(sample).Length != 0)
            {
                if (++_invalidSamples >= 10)
                {
                    AbortTrial("samples not comparable");
                    return ReferenceEpp;
                }
                return targetEpp;
            }
            List<AiSystemPerformanceSample> window = _phase switch
            {
                "A1" => _baseline,
                "B" => _candidate,
                "A2" => _reference,
                _ => _baseline
            };
            window.Add(sample);
            if (window.Count < AiSystemPerformancePolicy.SamplesPerWindow) return targetEpp;

            // Repeat only predeclared statistical noise and sampling gaps,
            // within the original six-minute experiment lease. A changed
            // workload, missing/invalid CPU, or thermal risk aborts without
            // resampling a "winning" candidate selectively.
            string blocker = AiSystemPerformancePolicy.WindowBlocker(window);
            if (blocker.Length != 0)
            {
                if (AiEppWindowRetryPolicy.CanRetry(
                        blocker, _phaseWindowRetries, _trialWindowRetries))
                {
                    _phaseWindowRetries++;
                    _trialWindowRetries++;
                    window.Clear();
                    _invalidSamples = 0;
                    LogService.Info("power",
                        $"EPP_ABA_RESAMPLE phase={_phase} reason={blocker} " +
                        $"phaseAttempt={_phaseWindowRetries} total={_trialWindowRetries}");
                    return targetEpp;
                }
                AbortTrial("noisy or incomplete window: " + blocker);
                return ReferenceEpp;
            }
            _phaseWindowRetries = 0;
            if (_phase == "A1") { _phase = "B"; return CandidateEpp; }
            if (_phase == "B") { _phase = "A2"; return ReferenceEpp; }

            AiPerformanceVerdict verdict = AiSystemPerformancePolicy.Compare(_baseline, _candidate, _reference);
            if (verdict.Accepted && ThermalGuard(_baseline, _candidate, _reference))
            {
                // Never enable a newly learned EPP based on volatile memory
                // alone. A crash would erase its evidence and invalidate the
                // rollback/restart decision. Commit BEFORE publishing approval.
                var approvedEvidence = new SavedState(
                    plan, Environment.OSVersion.Version.Build, CandidateEpp,
                    DateTime.UtcNow, verdict.Reason, CurrentCpuIdentity);
                bool persisted = Store(approvedEvidence);
                if (!CanActivateCandidate(verdict.Accepted, true, persisted))
                {
                    _saved = new(plan, Environment.OSVersion.Version.Build,
                        ReferenceEpp, DateTime.UtcNow,
                        "Trial interrupted: evidence persistence failure");
                    LogService.Info("power",
                        "EPP_ABA_PERSIST_DEFER candidate rejected until evidence is durable");
                    EndTrial();
                    return ReferenceEpp;
                }
                _saved = approvedEvidence;
                LogService.Info("power", "EPP_ABA_ACCEPT " + verdict.Reason);
                EndTrial();
                return CandidateEpp;
            }
            if (IsInconclusiveVerdict(verdict))
            {
                // A different foreground/memory/reference workload does NOT
                // measure whether EPP 12 was faster. Restore reference EPP
                // and retry after a quiet opportunity, not 24h as a loss.
                _saved = new(plan, Environment.OSVersion.Version.Build,
                    ReferenceEpp, DateTime.UtcNow,
                    "Trial inconclusive: " + verdict.Reason);
                Store(_saved);
                LogService.Info("power", "EPP_ABA_INCONCLUSIVE " + verdict.Reason);
                EndTrial();
                return ReferenceEpp;
            }
            _saved = new(plan, Environment.OSVersion.Version.Build, ReferenceEpp, DateTime.UtcNow,
                verdict.Accepted ? "candidate thermal regression" : verdict.Reason);
            Store(_saved);
            LogService.Info("power", "EPP_ABA_REJECT " + _saved.Evidence);
            EndTrial();
            return ReferenceEpp;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            AbortTrial("canceled");
            return ReferenceEpp;
        }
        catch (Exception ex)
        {
            LogService.Error("power", "EPP trial failed (restoring original EPP)", ex);
            AbortTrial("failure");
            return ReferenceEpp;
        }
    }


    public string StatusText => _phase.Length != 0
        ? "EPP A/B/A: " + _phase
        : IsApproved(_saved, _currentPlan, Environment.OSVersion.Version.Build)
            ? "EPP A/B/A: zlepšení ověřeno"
            : RustNativeCore.EppEvidence(5, _saved.Evidence) == 1
                ? "EPP A/B/A: přerušeno, automatické opakování s prodlevou"
                : HasInconclusiveEvidence(_saved.Evidence)
                    ? "EPP A/B/A: neporovnatelné zatížení, opakování po zklidnění"
                    : "EPP: výchozí režim";


}
