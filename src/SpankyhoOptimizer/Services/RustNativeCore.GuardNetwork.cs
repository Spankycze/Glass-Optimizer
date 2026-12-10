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


    // ========================================================================
    // NetworkTransitionStateService Managed Wrappers
    // ========================================================================


    // ========================================================================
    // BufferbloatDiagnosticService Managed Wrappers
    // ========================================================================


}
