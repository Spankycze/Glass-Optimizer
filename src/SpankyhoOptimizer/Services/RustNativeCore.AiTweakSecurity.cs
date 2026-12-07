using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint AiTweakSecurityAbi = 0x000D8C00;
    private static int _aiTweakSecurityAbi = -1;

    private static bool AiTweakSecurityAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiTweakSecurityAbi < 0)
                _aiTweakSecurityAbi = Version >= AiTweakSecurityAbi ? 1 : 0;
            return _aiTweakSecurityAbi == 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TrialSampleNativeInput
    {
        public long SampleUtcTicks;
        public long TrialStartedUtcTicks;
        public long MaxPriorUtcTicks;
        public long LastPhaseSampleUtcTicks;
        public int PhaseSampleCount;
        public int SamplesPerWindow;
        public byte HasPriorSamples;
        public byte HasBaselineWorkload;
        public byte WorkloadMatchesBaseline;
        public byte Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SecurityHealthSnapshotNative
    {
        public int Total;
        public int Compliant;
        public uint PresentMask;
        public uint CompliantMask;
        public int V0, V1, V2, V3, V4, V5, V6, V7, V8, V9, V10;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_trial_phase_valid(
        [MarshalAs(UnmanagedType.LPWStr)] string? phase);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_evaluate_sample_guard(
        long nowUtcTicks,
        long sampleUtcTicks,
        byte gameActive,
        double load);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_evaluate_trial_sample(
        ref TrialSampleNativeInput input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_clamp_observation_seconds(int configured);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_clamp_cooldown_seconds(int configured);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_history_trim_count(int currentCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_security_probe_health(
        out SecurityHealthSnapshotNative snapshot);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_security_read_target(
        int targetIndex,
        out byte exists,
        out int value);

    internal static bool TryValidateAiTweakTrialPhase(string? phase, out bool valid)
    {
        valid = false;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            int rc = spanky_ai_tweak_trial_phase_valid(phase);
            valid = rc is >= 0 and <= 5;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateAiTweakSampleGuard(
        DateTime nowUtc,
        DateTime sampleUtc,
        bool gameActive,
        double load,
        out string blocker)
    {
        blocker = string.Empty;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            int rc = spanky_ai_tweak_evaluate_sample_guard(
                nowUtc.Ticks,
                sampleUtc.Ticks,
                (byte)(gameActive ? 1 : 0),
                load);
            switch (rc)
            {
                case 0: blocker = string.Empty; return true;
                case 1: blocker = "Stale/future sample"; return true;
                case 2: blocker = "Game guard"; return true;
                case 3: blocker = "High-load guard"; return true;
                default: return false;
            }
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateAiTweakTrialSample(
        TrialSampleNativeInput input,
        out int decision)
    {
        decision = -1;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            int rc = spanky_ai_tweak_evaluate_trial_sample(ref input);
            if (rc is < 0 or > 5)
                return false;
            decision = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClampAiTweakObservationSeconds(int configured, out int seconds)
    {
        seconds = 180;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            seconds = spanky_ai_tweak_clamp_observation_seconds(configured);
            return seconds is >= 0 and <= 3600;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClampAiTweakCooldownSeconds(int configured, out int seconds)
    {
        seconds = 0;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            seconds = spanky_ai_tweak_clamp_cooldown_seconds(configured);
            return seconds is >= 0 and <= 3600;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryGetAiTweakHistoryTrimCount(int currentCount, out int trimCount)
    {
        trimCount = 0;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            int rc = spanky_ai_tweak_history_trim_count(currentCount);
            if (rc < 0)
                return false;
            trimCount = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryProbeAiSecurityHealth(out int total, out int compliant)
    {
        total = 0;
        compliant = 0;
        if (!AiTweakSecurityAvailable)
            return false;
        try
        {
            int rc = spanky_ai_security_probe_health(out SecurityHealthSnapshotNative snapshot);
            if (rc != 0 || snapshot.Total <= 0)
                return false;
            total = snapshot.Total;
            compliant = snapshot.Compliant;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryReadAiSecurityTarget(int targetIndex, out bool exists, out int value)
    {
        exists = false;
        value = 0;
        if (!AiTweakSecurityAvailable || targetIndex < 0)
            return false;
        try
        {
            int rc = spanky_ai_security_read_target(targetIndex, out byte present, out int read);
            if (rc != 0)
                return false;
            exists = present != 0;
            value = read;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiTweakSecurityAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
