using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int FanAiTickEvidenceAbi = 0x000D5900;
    private static int _fanAiTickEvidenceAbi = -1;

    private static bool FanAiTickEvidenceAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_fanAiTickEvidenceAbi < 0)
                _fanAiTickEvidenceAbi =
                    Version >= FanAiTickEvidenceAbi ? 1 : 0;
            return _fanAiTickEvidenceAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_ai_tick_evidence(
        long capturedTicks, long statusUpdatedTicks, long nowTicks,
        byte statusPresent, byte cpuEvidenceAvailable,
        long statusWindowHandle, int statusProcessId,
        long liveWindowHandle, int liveProcessId);

    private static bool TryFanAiTickEvidence(
        long capturedTicks, long statusUpdatedTicks, long nowTicks,
        byte statusPresent, byte cpuEvidenceAvailable,
        long statusWindowHandle, int statusProcessId,
        long liveWindowHandle, int liveProcessId, out bool canUseEvidence)
    {
        canUseEvidence = false;
        if (!FanAiTickEvidenceAvailable)
            return false;
        try
        {
            int result = spanky_fan_ai_tick_evidence(
                capturedTicks, statusUpdatedTicks, nowTicks,
                statusPresent, cpuEvidenceAvailable,
                statusWindowHandle, statusProcessId,
                liveWindowHandle, liveProcessId);
            if (result is < 0 or > 1)
                return false;
            canUseEvidence = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _fanAiTickEvidenceAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryFanAiTickObservationEvidence(
        DateTime capturedUtc, bool statusPresent, DateTime statusUpdatedUtc, DateTime nowUtc,
        bool cpuEvidenceAvailable, long statusWindowHandle, int statusProcessId,
        nint liveWindowHandle, int liveProcessId, out bool canUseEvidence) =>
        TryFanAiTickEvidence(
            capturedUtc.Ticks, statusPresent ? statusUpdatedUtc.Ticks : 0, nowUtc.Ticks,
            (byte)(statusPresent ? 1 : 0), (byte)(cpuEvidenceAvailable ? 1 : 0),
            statusWindowHandle, statusPresent ? statusProcessId : 0,
            liveWindowHandle, liveProcessId, out canUseEvidence);
}
