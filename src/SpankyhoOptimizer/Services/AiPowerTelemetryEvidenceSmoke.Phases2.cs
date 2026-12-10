using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Pure production-policy checks. No powercfg, service, registry or fan writes.
internal static partial class AiPowerTelemetryEvidenceSmoke
{

    private static void ExerciseVerdictClassificationCooldownPath(AiSystemPerformanceSample[] a, AiSystemPerformanceSample[] b, AiSystemPerformanceSample[] a2, DateTime start)
    {
        // Exercise the entire verdict -> classification -> persisted cooldown
        // path rather than checking manually constructed reason strings alone.
        AiPerformanceVerdict thermalDrift = AiSystemPerformancePolicy.Compare(
            a, Window(start, 60, 8, 56, 2), a2);
        AiPerformanceVerdict schedulerDrift = AiSystemPerformancePolicy.Compare(
            a, b, Window(start, 120, 10, 50, 4));
        AiPerformanceVerdict candidateRegression = AiSystemPerformancePolicy.Compare(
            a, Window(start, 60, 8, 50, 4), a2);
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveVerdict(thermalDrift),
            "temperature drift verdict eligible for quiet retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.IsInconclusiveVerdict(schedulerDrift),
            "scheduler drift verdict eligible for quiet retry");
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsInconclusiveVerdict(candidateRegression),
            "candidate scheduler regression never classified as inconclusive");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(
            "Trial inconclusive: " + thermalDrift.Reason) == TimeSpan.FromMinutes(20),
            "production thermal verdict persisted with short retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(
            "Trial inconclusive: " + schedulerDrift.Reason) == TimeSpan.FromMinutes(20),
            "production scheduler verdict persisted with short retry");
        CheckTelemetryEvidence(AdaptivePowerEppTuner.RetryCooldownForEvidence(candidateRegression.Reason)
            == TimeSpan.FromHours(24), "production candidate regression retains long cooldown");
    }

    private static async Task<AiSystemPerformanceProbe> VerifyNativeProbeConcurrencyAsync()
    {
        // Verify that the native process probe can be awaited concurrently
        // without overlapping its mutable CPU history, and respects cancellation.
        var coldProbe = new AiSystemPerformanceProbe();
        long coldStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var cold = await coldProbe.SampleAsync(System.Threading.CancellationToken.None);
        double coldMs = System.Diagnostics.Stopwatch.GetElapsedTime(coldStart).TotalMilliseconds;
        LogService.Info("power", $"AI_PROBE_INVALID_FASTPATH coldMs={coldMs:0.000} " +
            $"fixedWorkSkipped={double.IsNaN(cold.FixedWorkMs)} " +
            $"schedulerSkipped={double.IsNaN(cold.SchedulerDelayMs)}");
        CheckTelemetryEvidence(!cold.Valid && double.IsNaN(cold.FixedWorkMs) &&
            double.IsNaN(cold.SchedulerDelayMs),
            "invalid cold native probe skips unnecessary scheduler and fixed-work test");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.SampleBlocker(cold).Length != 0,
            "early-invalid probe remains excluded from A/B/A approval");
        return coldProbe;
    }

    private static async Task<AiSystemPerformanceProbe> VerifyNativeCpuSamplingIntervalAsync(AiSystemPerformanceProbe coldProbe)
    {
        // Native CPU counters need a normal sampling interval after cold start.
        await Task.Delay(TimeSpan.FromSeconds(5));
        var warmed = await coldProbe.SampleAsync(System.Threading.CancellationToken.None);
        CheckTelemetryEvidence(!warmed.Valid && warmed.Reason == "Fixed-work measurement requires warm-up" &&
            double.IsFinite(warmed.FixedWorkMs) && warmed.FixedWorkMs > 0,
            "first executed fixed-work test is excluded from EPP evidence");
        CheckTelemetryEvidence(AiSystemPerformancePolicy.SampleBlocker(warmed).Length != 0,
            "warm-up result cannot approve EPP");
        var probe = new AiSystemPerformanceProbe();
        using (var canceled = new System.Threading.CancellationTokenSource())
        {
            canceled.Cancel();
            bool observedCancellation = false;
            try { await probe.SampleAsync(canceled.Token); }
            catch (OperationCanceledException) { observedCancellation = true; }
            CheckTelemetryEvidence(observedCancellation, "canceled native probe does not start process traversal");
        }
        var firstProbe = probe.SampleAsync(System.Threading.CancellationToken.None);
        var secondProbe = probe.SampleAsync(System.Threading.CancellationToken.None);
        await Task.WhenAll(firstProbe, secondProbe);
        CheckTelemetryEvidence(firstProbe.Result.Utc <= secondProbe.Result.Utc,
            "concurrent probe requests serialize measurement timestamps");
        var burstProbe = new AiSystemPerformanceProbe();
        var burst = new Task<AiSystemPerformanceSample>[12];
        for (int i = 0; i < burst.Length; i++)
            burst[i] = burstProbe.SampleAsync(System.Threading.CancellationToken.None);
        var burstResults = await Task.WhenAll(burst);
        CheckTelemetryEvidence(Array.Exists(burstResults, s => AdaptivePowerEppTuner.IsSamplerBusy(s)),
            "burst rejects excess queued native reads instead of building backlog");
        CheckTelemetryEvidence(Array.TrueForAll(burstResults, s => s.Valid ||
            AiSystemPerformancePolicy.SampleBlocker(s).Length != 0),
            "every skipped sample is rejected by candidate evidence policy");
        return probe;
    }

    private static async Task VerifyCancellationBacklogSlotAsync()
    {
        // Cancellation of a queued call must release its reserved backlog slot.
        // A subsequent request must still complete: no semaphore leak/deadlock.
        var cancellationProbe = new AiSystemPerformanceProbe();
        var running = cancellationProbe.SampleAsync(System.Threading.CancellationToken.None);
        using (var queueCancellation = new System.Threading.CancellationTokenSource())
        {
            var queued = cancellationProbe.SampleAsync(queueCancellation.Token);
            queueCancellation.Cancel();
            bool queuedCanceled = false;
            try { await queued; }
            catch (OperationCanceledException) { queuedCanceled = true; }
            CheckTelemetryEvidence(queuedCanceled, "queued native sample honors cancellation");
        }
        await running;
        var recovered = await cancellationProbe.SampleAsync(System.Threading.CancellationToken.None);
        CheckTelemetryEvidence(recovered.Reason != "Native process sampler busy; stale queued read skipped",
            "canceled queued sample releases capacity for subsequent reads");
    }

    private static async Task VerifySerializationGateStallAsync()
    {
        // Force the serialization gate closed without running or stalling any
        // real Windows process operation. Exercise the actual two-second bound.
        var stalledProbe = new AiSystemPerformanceProbe();
        var gateField = typeof(AiSystemPerformanceProbe).GetField("_sampleGate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var gate = gateField?.GetValue(stalledProbe) as System.Threading.SemaphoreSlim;
        CheckTelemetryEvidence(gate is not null, "native probe serialization gate exists");
        await gate!.WaitAsync();
        try
        {
            long timeoutStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var stalled = await stalledProbe.SampleAsync(System.Threading.CancellationToken.None);
            double waitedMs = System.Diagnostics.Stopwatch.GetElapsedTime(timeoutStart).TotalMilliseconds;
            CheckTelemetryEvidence(AdaptivePowerEppTuner.IsSamplerBusy(stalled),
                "stalled queued probe returns invalid busy result");
            CheckTelemetryEvidence(waitedMs >= 1900 && waitedMs < 3500,
                "stalled queued probe obeys bounded two-second wait");
            CheckTelemetryEvidence(AiSystemPerformancePolicy.SampleBlocker(stalled).Length != 0,
                "timed-out queued probe cannot count as EPP evidence");
        }
        finally
        {
            gate.Release();
        }
        var afterTimeout = await stalledProbe.SampleAsync(System.Threading.CancellationToken.None);
        CheckTelemetryEvidence(!AdaptivePowerEppTuner.IsSamplerBusy(afterTimeout),
            "timed-out queued probe releases backlog capacity");
    }

    private static async Task MeasureCallerLatencyDeltas(AiSystemPerformanceProbe probe)
    {
        // Measure caller-side latency and process-resource deltas using a
        // completed warm-up. This is observational, not an A/B performance claim.
        using (var current = System.Diagnostics.Process.GetCurrentProcess())
        {
            current.Refresh();
            long ramBefore = current.WorkingSet64;
            int handlesBefore = current.HandleCount;
            var cpuBefore = current.TotalProcessorTime;
            long callerMaxTicks = 0;
            long callerSumTicks = 0;
            long completionMaxTicks = 0;
            long completionSumTicks = 0;
            const int runs = 8;
            for (int i = 0; i < runs; i++)
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                Task<AiSystemPerformanceSample> pending = probe.SampleAsync(
                    System.Threading.CancellationToken.None);
                long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - begin;
                callerMaxTicks = Math.Max(callerMaxTicks, elapsed);
                callerSumTicks += elapsed;
                await pending;
                long completedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - begin;
                completionMaxTicks = Math.Max(completionMaxTicks, completedTicks);
                completionSumTicks += completedTicks;
            }
            current.Refresh();
            double tickMs = 1000d / System.Diagnostics.Stopwatch.Frequency;
            LogService.Info("power", $"AI_PROBE_CALLER_MEASURE n={runs} " +
                $"meanMs={callerSumTicks * tickMs / runs:0.000} " +
                $"maxMs={callerMaxTicks * tickMs:0.000} " +
                $"completeMeanMs={completionSumTicks * tickMs / runs:0.000} " +
                $"completeMaxMs={completionMaxTicks * tickMs:0.000} " +
                $"cpuDeltaMs={(current.TotalProcessorTime - cpuBefore).TotalMilliseconds:0.0} " +
                $"ramDeltaKb={(current.WorkingSet64 - ramBefore) / 1024} " +
                $"handleDelta={current.HandleCount - handlesBefore}");
        }
    }
}



