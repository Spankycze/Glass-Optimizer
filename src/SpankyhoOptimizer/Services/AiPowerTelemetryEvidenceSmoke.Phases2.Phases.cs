using System;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiPowerTelemetryEvidenceSmoke
{

    private static async Task<AiSystemPerformanceProbe> VerifyNativeCpuSamplingIntervalAsyncPhase(AiSystemPerformanceProbe probe)
    {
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
}
