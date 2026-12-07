using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint GuardNetworkAbi = 0x000D9000;
    private static int _guardNetworkAbi = -1;

    internal const int PpgHostAttrOk = 0;
    internal const int PpgHostAttrDirReparse = 1;
    internal const int PpgHostAttrHostReparseOrDir = 2;

    internal const int NetParityNoMarker = 0;
    internal const int NetParityMatch = 1;
    internal const int NetParityMismatch = 2;

    internal const int BufferbloatGradeInsufficient = 0;
    internal const int BufferbloatGradeLow = 1;
    internal const int BufferbloatGradeModerate = 2;
    internal const int BufferbloatGradeSevere = 3;

    private static bool GuardNetworkAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_guardNetworkAbi < 0)
                _guardNetworkAbi = Version >= GuardNetworkAbi ? 1 : 0;
            return _guardNetworkAbi == 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerPlanGuardCreateParamsNative
    {
        public int Epp;
        public int CoreMin;
        public int IncThreshold;
        public int DecThreshold;
        public int PerfCheckMs;
        public byte Boot;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferbloatPhaseStatsNative
    {
        public double AverageMs;
        public double P95Ms;
        public double JitterMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferbloatReportInputNative
    {
        public double IdleAverageMs;
        public double DownloadAverageMs;
        public double UploadAverageMs;
        public int IdleReceived;
        public byte DownEvidence;
        public byte UpEvidence;
        public byte Reserved0;
        public byte Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BufferbloatReportEvalNative
    {
        public double DownloadDeltaMs;
        public double UploadDeltaMs;
        public double MaxRiseMs;
        public int Grade;
        public byte HasValidComparison;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ppg_is_host_version_current(
        [MarshalAs(UnmanagedType.LPWStr)] string hostVersion,
        [MarshalAs(UnmanagedType.LPWStr)] string appVersion);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_ppg_build_create_arguments(
        [MarshalAs(UnmanagedType.LPWStr)] string normalizedGuid,
        [MarshalAs(UnmanagedType.LPWStr)] string hostPath,
        in PowerPlanGuardCreateParamsNative createParams,
        [Out] byte[]? buffer,
        nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ppg_validate_host_attributes(
        uint dirAttributes,
        uint hostAttributes,
        byte hasLinkTarget);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_net_transition_cache_fresh(
        byte hasCache,
        long cacheAtTicks,
        long nowTicks,
        long ttlTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_net_transition_is_snapshot_cacheable(
        byte success,
        [MarshalAs(UnmanagedType.LPWStr)] string? stdoutText);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_net_transition_check_batch_parity(
        [MarshalAs(UnmanagedType.LPWStr)] string standaloneStdout,
        [MarshalAs(UnmanagedType.LPWStr)] string batchStdout,
        [Out] byte[]? markerBuf,
        nuint markerCap,
        out nuint outMarkerLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_bufferbloat_phase_stats(
        [In] double[]? values,
        uint count,
        out BufferbloatPhaseStatsNative result);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_bufferbloat_has_evidence(
        int idleReceived,
        int loadedReceived,
        int probesDuringTraffic,
        long transferBytes,
        long minimumBytes);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_bufferbloat_evaluate_report(
        in BufferbloatReportInputNative input,
        out BufferbloatReportEvalNative result);

    // ========================================================================
    // PowerPlanGuardService Managed Wrappers
    // ========================================================================

    internal static bool TryIsGuardHostVersionCurrent(
        string hostVersion,
        string appVersion,
        out bool isCurrent)
    {
        isCurrent = false;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            int verdict = spanky_ppg_is_host_version_current(hostVersion, appVersion);
            if (verdict is not (0 or 1))
                return false;
            isCurrent = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryBuildGuardCreateArguments(
        string normalizedGuid,
        string hostPath,
        bool boot,
        int epp,
        int coreMin,
        int incThreshold,
        int decThreshold,
        int perfCheckMs,
        out string arguments)
    {
        arguments = string.Empty;
        if (!GuardNetworkAvailable || string.IsNullOrEmpty(normalizedGuid) || string.IsNullOrEmpty(hostPath))
            return false;
        try
        {
            var nativeParams = new PowerPlanGuardCreateParamsNative
            {
                Epp = epp,
                CoreMin = coreMin,
                IncThreshold = incThreshold,
                DecThreshold = decThreshold,
                PerfCheckMs = perfCheckMs,
                Boot = (byte)(boot ? 1 : 0),
            };
            nint probe = spanky_ppg_build_create_arguments(
                normalizedGuid, hostPath, in nativeParams, null, 0);
            if (probe >= -1)
                return false;
            nint required = -probe;
            if (required <= 1 || required > 65_536)
                return false;
            byte[] buffer = new byte[(int)required];
            nint written = spanky_ppg_build_create_arguments(
                normalizedGuid, hostPath, in nativeParams, buffer, (nuint)buffer.Length);
            if (written < 0 || written >= buffer.Length)
                return false;
            arguments = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryValidateGuardHostAttributes(
        uint dirAttributes,
        uint hostAttributes,
        bool hasLinkTarget,
        out int verdict)
    {
        verdict = PpgHostAttrOk;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            int raw = spanky_ppg_validate_host_attributes(
                dirAttributes,
                hostAttributes,
                (byte)(hasLinkTarget ? 1 : 0));
            if (raw is < PpgHostAttrOk or > PpgHostAttrHostReparseOrDir)
                return false;
            verdict = raw;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    // ========================================================================
    // NetworkTransitionStateService Managed Wrappers
    // ========================================================================

    internal static bool TryIsNetTransitionCacheFresh(
        bool hasCache,
        DateTime cacheAtUtc,
        DateTime nowUtc,
        TimeSpan ttl,
        out bool isFresh)
    {
        isFresh = false;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            int verdict = spanky_net_transition_cache_fresh(
                (byte)(hasCache ? 1 : 0),
                cacheAtUtc.Ticks,
                nowUtc.Ticks,
                ttl.Ticks);
            if (verdict is not (0 or 1))
                return false;
            isFresh = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsNetTransitionSnapshotCacheable(
        bool success,
        string? stdoutText,
        out bool cacheable)
    {
        cacheable = false;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            int verdict = spanky_net_transition_is_snapshot_cacheable(
                (byte)(success ? 1 : 0),
                stdoutText);
            if (verdict is not (0 or 1))
                return false;
            cacheable = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryCheckNetTransitionBatchParity(
        string standaloneStdout,
        string batchStdout,
        out int parityCode,
        out string? missingMarker)
    {
        parityCode = NetParityNoMarker;
        missingMarker = null;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            byte[] markerBuf = new byte[512];
            int verdict = spanky_net_transition_check_batch_parity(
                standaloneStdout,
                batchStdout,
                markerBuf,
                (nuint)markerBuf.Length,
                out nuint outLen);
            if (verdict is < NetParityNoMarker or > NetParityMismatch)
                return false;
            parityCode = verdict;
            if (verdict == NetParityMismatch && outLen > 0 && outLen <= (nuint)markerBuf.Length)
                missingMarker = Encoding.UTF8.GetString(markerBuf, 0, (int)outLen);
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    // ========================================================================
    // BufferbloatDiagnosticService Managed Wrappers
    // ========================================================================

    internal static bool TryComputeBufferbloatPhaseStats(
        double[] values,
        int count,
        out double averageMs,
        out double p95Ms,
        out double jitterMs)
    {
        averageMs = p95Ms = jitterMs = 0;
        if (values is null || count < 0 || count > values.Length || count > 256 || !GuardNetworkAvailable)
            return false;
        try
        {
            int verdict = spanky_bufferbloat_phase_stats(
                count == 0 ? null : values,
                (uint)count,
                out var native);
            if (verdict != 1)
                return false;
            averageMs = native.AverageMs;
            p95Ms = native.P95Ms;
            jitterMs = native.JitterMs;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryBufferbloatHasEvidence(
        int idleReceived,
        int loadedReceived,
        int probesDuringTraffic,
        long transferBytes,
        long minimumBytes,
        out bool hasEvidence)
    {
        hasEvidence = false;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            int verdict = spanky_bufferbloat_has_evidence(
                idleReceived,
                loadedReceived,
                probesDuringTraffic,
                transferBytes,
                minimumBytes);
            if (verdict is not (0 or 1))
                return false;
            hasEvidence = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateBufferbloatReport(
        double idleAverageMs,
        double downloadAverageMs,
        double uploadAverageMs,
        int idleReceived,
        bool downEvidence,
        bool upEvidence,
        out BufferbloatReportEvalNative evaluation)
    {
        evaluation = default;
        if (!GuardNetworkAvailable)
            return false;
        try
        {
            var input = new BufferbloatReportInputNative
            {
                IdleAverageMs = idleAverageMs,
                DownloadAverageMs = downloadAverageMs,
                UploadAverageMs = uploadAverageMs,
                IdleReceived = idleReceived,
                DownEvidence = (byte)(downEvidence ? 1 : 0),
                UpEvidence = (byte)(upEvidence ? 1 : 0),
            };
            int verdict = spanky_bufferbloat_evaluate_report(in input, out evaluation);
            return verdict == 1;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
