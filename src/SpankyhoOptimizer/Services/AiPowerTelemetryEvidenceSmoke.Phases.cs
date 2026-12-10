using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Pure production-policy checks. No powercfg, service, registry or fan writes.
internal static partial class AiPowerTelemetryEvidenceSmoke
{

    private static void CheckTelemetryEvidence(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException("AI_POWER_EVIDENCE_SMOKE_FAIL: " + scenario);
    }

    private static AiSystemPerformanceSample[] Window(DateTime start, int offsetSeconds, double fixedMs,
        double tempC, double schedulerMs)
    {
        var samples = new AiSystemPerformanceSample[6];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = new AiSystemPerformanceSample(
                start.AddSeconds(offsetSeconds + i * 6), 20, 4096,
                schedulerMs, fixedMs, "stable-test-workload", tempC,
                true, "", "", 10);
        return samples;
    }

    private static void CheckPowerUsabilityCases()
    {
        // 1-8: Distinguish real measured CPU power from missing/faulty data.
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsablePower(0), "power zero valid");
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsablePower(88), "power 88 valid");
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsablePower(350), "workstation power valid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePower(double.NaN), "power NaN invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePower(double.PositiveInfinity), "power infinity invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePower(-1), "negative power invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePower(1001), "wildly high power invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePower(null), "missing power invalid");
    }

    private static void CheckClockMetadataCases()
    {
        // 9-13: Clock metadata can be absent without inventing turbo demand.
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsableClock(3800), "normal turbo clock");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableClock(0), "clock zero invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableClock(double.PositiveInfinity), "clock infinity invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableClock(15000), "clock physically implausible");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableClock(null), "clock missing");
    }

    private static void CheckConfidenceAndAnomalyCases()
    {
        // 14-18: Confidence and anomaly scores are normalized evidence only.
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsableConfidence(100), "confidence high valid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableConfidence(double.PositiveInfinity), "confidence infinity invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableConfidence(-1), "confidence negative invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableAnomaly(double.NaN), "anomaly NaN invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableAnomaly(101), "anomaly out of range");
    }

    private static void CheckThermalPlausibilityCases()
    {
        // 19-22: Implausible temperatures are not a real thermal emergency.
        CheckTelemetryEvidence(AiPowerTelemetryEvidencePolicy.HasUsablePredictedTemperature(85), "thermal 85 valid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePredictedTemperature(double.PositiveInfinity), "thermal infinity invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsablePredictedTemperature(140), "thermal 140 invalid");
        CheckTelemetryEvidence(!AiPowerTelemetryEvidencePolicy.HasUsableCpuTemperature(-273), "temperature impossible");
    }

    private static void CheckMeasuredPowerDemandCases()
    {
        // 23-26: Measured wattage and clock can justify performance; invalid
        // sensors alone must never create artificial performance demand.
        CheckTelemetryEvidence(AiPowerDemandPolicy.HasPerformanceDemand(
            false, 42, 100, null, 0, AiWorkloadClass.Background), "valid power demand");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.HasPerformanceDemand(
            false, 42, double.PositiveInfinity, double.PositiveInfinity, 0, AiWorkloadClass.Background),
            "invalid power and clock do not create demand");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.HasPerformanceDemand(
            false, 51, null, null, double.PositiveInfinity, AiWorkloadClass.Background),
            "infinite anomaly ignored");
        CheckTelemetryEvidence(AiPowerDemandPolicy.HasPerformanceDemand(
            true, 4, null, null, 0, AiWorkloadClass.Game), "game still immediate performance");
    }

    private static void CheckCpuFallbackDemandCases()
    {
        // 27-30: Existing CPU-load and conservative fallback remain functional.
        CheckTelemetryEvidence(AiPowerDemandPolicy.HasPerformanceDemand(
            false, double.NaN, null, null, 0), "unknown CPU retains performance");
        CheckTelemetryEvidence(AiPowerDemandPolicy.HasPerformanceDemand(
            false, 85, null, null, 0), "high CPU performance");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.HasPerformanceDemand(
            false, 5, null, null, 0), "idle CPU no demand");
        CheckTelemetryEvidence(AiPowerDemandPolicy.HasPerformanceDemand(
            false, 61, null, null, 0, AiWorkloadClass.Interactive), "interactive demand");
    }

    private static void CheckTrialVoteGainCases()
    {
        // 31-34: Trial vote gain must not convert a broken sensor into
        // urgent performance entry, while preserving genuine urgent demand.
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Background, 90, 40, double.PositiveInfinity) == 1,
            "infinite power no urgent vote");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Background, 90, 40, 105) == 3,
            "real high power urgent vote");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            false, AiWorkloadClass.Game, 100, 100, 100) == 0,
            "no signal no vote");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Interactive, 75, 61, null) == 2,
            "interactive burst quick entry");
    }

    private static void CheckPowerPolicyBoundaries()
    {
        // Power policy boundaries: preserve hysteresis, thermal safety and
        // immediate gaming admission only when performance demand is present.
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Game, 100, 12, null) == 3, "game fast admission");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Idle, 100, 10, null) == 1, "idle cannot fast admit");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Background, 90, 75, null) == 3, "measured high load fast admit");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.FallbackInteractiveVoteGain(
            AiWorkloadClass.Interactive, 60) == 2, "interactive fallback boundary");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.FallbackInteractiveVoteGain(
            AiWorkloadClass.Interactive, double.NaN) == 1, "invalid fallback load");

        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            false, AiWorkloadClass.Game, 100, double.NaN, null) == 0,
            "disabled demand cannot fast admit");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.PerformanceVoteGain(
            true, AiWorkloadClass.Interactive, 80, 59.9, null) == 2,
            "confident interactive near threshold");
        CheckTelemetryEvidence(AiPowerTransitionPolicy.FallbackInteractiveVoteGain(
            AiWorkloadClass.Background, 95) == 1,
            "background does not enter interactive fallback");
    }

    private static void CheckKnownGameAdmissionCases()
    {
        // Known-game admission must recognize executable names without treating
        // generic launchers, browsers or anti-cheat processes as games.
        CheckTelemetryEvidence(AiKnownGameProcessPolicy.IsKnownGame("cs2"), "game name admitted");
        CheckTelemetryEvidence(AiKnownGameProcessPolicy.IsKnownGame("CS2.EXE"), "game exe case insensitive");
        CheckTelemetryEvidence(AiKnownGameProcessPolicy.IsKnownGame("VALORANT-Win64-Shipping.exe"), "game shipping binary");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame("steam.exe"), "launcher rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame("chrome.exe"), "browser rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame("EasyAntiCheat.exe"), "anticheat rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame(null), "null process rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame(@"C:\\Games\\cs2.exe"), "path rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame("cs2.exe --launch"), "command line rejected");
        CheckTelemetryEvidence(!AiKnownGameProcessPolicy.IsKnownGame("cs2.exe:stream"), "stream alias rejected");
    }

    private static void CheckThermalGuardCases()
    {
        // 35-38: Actual thermal guard requires plausible sensor evidence.
        CheckTelemetryEvidence(AiPowerDemandPolicy.ShouldThermalGuard(false, 80, 35, 80),
            "real thermal protection retained");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.ShouldThermalGuard(false, double.PositiveInfinity, 35, 80),
            "thermal infinity cannot force fake guard");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.ShouldThermalGuard(false, 80, 35, double.PositiveInfinity),
            "infinite confidence not admissible");
        CheckTelemetryEvidence(!AiPowerDemandPolicy.ShouldThermalGuard(true, 80, 35, 80),
            "gaming thermal routing unchanged");
    }

    private static void CheckAbaComparabilityCases()
    {
        // A/B/A comparability regression: candidate temperature and recovered
        // scheduler latency must stay comparable even if fixed work is faster.
        DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        CheckTelemetryEvidence(AiSystemPerformancePolicy.SampleBlocker(
            new AiSystemPerformanceSample(start, 20, 4096, 2, 10,
                "stable-test-workload", -90, true, "", "", 10)).Length != 0,
            "implausible negative CPU temperature rejects measured trial");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.SampleBlocker(
            new AiSystemPerformanceSample(start, 20, 4096, 2, 10,
                "stable-test-workload", 150, true, "", "", 10)).Length != 0,
            "implausible high CPU temperature rejects measured trial");
    }

    private static (AiSystemPerformanceSample[] A, AiSystemPerformanceSample[] B, AiSystemPerformanceSample[] A2) CheckSkippedBusyGapCases()
    {
        DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var gapWindow = Window(start, 0, 10, 50, 2);
        // Skipped/busy samples must never conceal an excessive time gap.
        gapWindow[3] = gapWindow[3] with { Utc = gapWindow[3].Utc.AddSeconds(46) };
        for (int i = 4; i < gapWindow.Length; i++)
            gapWindow[i] = gapWindow[i] with { Utc = gapWindow[i].Utc.AddSeconds(46) };
        CheckTelemetryEvidence(AiSystemPerformancePolicy.WindowBlocker(gapWindow) ==
            "Duplicate/out-of-order/gapped measurements",
            "skipped native reads cannot create a comparable A/B/A window across a long gap");
        var a = Window(start, 0, 10, 50, 2);
        var b = Window(start, 60, 8, 50, 2);
        var a2 = Window(start, 120, 10, 50, 2);
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, a2).Accepted,
            "stable A/B/A measurable gain accepted");
        var noisyCandidate = Window(start, 60, 8.25, 50, 2);
        for (int i = 3; i < noisyCandidate.Length; i++)
            noisyCandidate[i] = noisyCandidate[i] with { FixedWorkMs = 9.35 };
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, noisyCandidate, a2).Accepted,
            "candidate dispersion prevents false measured gain");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 56, 2), a2).Accepted,
            "candidate thermal drift rejected");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 4)).Accepted,
            "recovered scheduler drift rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 55, 2), a2).Accepted,
            "candidate thermal boundary plus five accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, Window(start, 60, 8, 44, 2), a2).Accepted,
            "candidate thermal drop of six rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 53, 2)).Accepted,
            "reference temperature boundary plus three accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 54, 2)).Accepted,
            "reference temperature plus four rejected");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 3)).Accepted,
            "reference scheduler boundary plus one accepted");
        CheckTelemetryEvidence(!AiSystemPerformancePolicy.Compare(a, b, Window(start, 120, 10, 50, 0.5)).Accepted,
            "reference scheduler decrease beyond one rejected");

        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveReason(
            "Temperature changed between A/B/A windows; inconclusive"),
            "thermal comparison is inconclusive, not candidate rejection");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveReason(
            "Reference scheduler-delay changed; inconclusive"),
            "reference scheduler shift is inconclusive, not candidate rejection");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.HasInconclusiveEvidence(
            "Trial inconclusive: Reference scheduler-delay changed; inconclusive"),
            "persisted reference scheduler shift uses inconclusive cooldown");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsInconclusiveReason("Scheduler-delay regression"),
            "candidate scheduler regression remains rejection");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsInconclusiveReason(
            "No significant repeatable fixed-work improvement"),
            "inadequate measured gain remains rejection");
        DateTime verdictAt = start.AddHours(1);
        const string thermalEvidence = "Trial inconclusive: Temperature changed between A/B/A windows; inconclusive";
        const string schedulerEvidence = "Trial inconclusive: Reference scheduler-delay changed; inconclusive";
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(thermalEvidence) == TimeSpan.FromMinutes(20),
            "temperature drift uses twenty-minute retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(schedulerEvidence) == TimeSpan.FromMinutes(20),
            "scheduler drift uses twenty-minute retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsRetryCooldownActive(verdictAt, thermalEvidence, verdictAt.AddMinutes(19)),
            "temperature retry blocked before cooldown expires");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsRetryCooldownActive(verdictAt, thermalEvidence, verdictAt.AddMinutes(20)),
            "temperature retry allowed at cooldown boundary");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence("Scheduler-delay regression") == TimeSpan.FromHours(24),
            "real scheduler regression keeps twenty-four-hour cooldown");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.HasInconclusiveEvidence(
            "Trial inconclusive: Scheduler-delay regression"),
            "forged inconclusive prefix cannot shorten candidate regression cooldown");
        return (a, b, a2);
    }
}


