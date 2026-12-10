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
        var (gateHandled, gateResult, targetEpp) = TickTrialGatePhase(plan, activeEpp);
        if (gateHandled) return gateResult;
        return await TickSamplePhaseAsync(plan, targetEpp, token);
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
