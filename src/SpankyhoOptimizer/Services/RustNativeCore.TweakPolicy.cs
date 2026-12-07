using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint TweakPolicyAbi = 0x000D8A00;

    internal const int TweakVerdictManual = 0;
    internal const int TweakVerdictNeedsRevalidation = 1;
    internal const int TweakVerdictChecking = 2;
    internal const int TweakVerdictRequiresElevation = 3;
    internal const int TweakVerdictUnsupported = 4;
    internal const int TweakVerdictRequiresRestart = 5;
    internal const int TweakVerdictNeedsAttention = 6;
    internal const int TweakVerdictRecommended = 7;
    internal const int TweakVerdictAdvanced = 8;

    internal const int TweakCompatStaticSupported = 0;
    internal const int TweakCompatStaticBuildTooLow = 1;
    internal const int TweakCompatStaticMissingPsMmAgent = 2;

    internal const int TweakCompatHwSupported = 0;
    internal const int TweakCompatHwGpuMismatch = 1;
    internal const int TweakCompatHwScopeNotFound = 2;

    internal const uint TweakHwFlagBluetooth = 1u << 0;
    internal const uint TweakHwFlagOptical = 1u << 1;
    internal const uint TweakHwFlagSerial = 1u << 2;
    internal const uint TweakHwFlagFloppy = 1u << 3;
    internal const uint TweakHwFlagNetwork = 1u << 4;

    internal const byte TweakVersionUnsupported = 0;
    internal const byte TweakVersionSupportedTested = 1;
    internal const byte TweakVersionSupportedNewer = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakPolicyNativeInput
    {
        public int ExecutionState;
        public int Risk;
        public int ViewMode;
        public byte IsLoaded;
        public byte Recommended;
        public byte LazyDetect;
        public byte NeedsRevalidation;
        public byte HasLastError;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakPolicyNativeEval
    {
        public int VerdictCode;
        public byte CanEdit;
        public byte Supported;
        public byte PendingLazyCheck;
        public byte Revalidate;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakVersionMatrixNativeResult
    {
        public byte Supported;
        public byte Tested;
        public byte StatusCode;
        public byte Reserved;
        public int TestedThroughBuild;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_policy_evaluate(
        in TweakPolicyNativeInput input,
        out TweakPolicyNativeEval eval);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_compat_check_static(
        [MarshalAs(UnmanagedType.LPWStr)] string tweakId,
        int minWindowsBuild,
        int currentBuild,
        byte psMmAgent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_compat_check_hardware_scope(
        [MarshalAs(UnmanagedType.LPWStr)] string scope,
        [MarshalAs(UnmanagedType.LPWStr)] string? gpuVendor,
        byte hasGpu,
        uint hwFlags);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_version_matrix_check(
        int currentBuild,
        int minWindowsBuild,
        int testedThroughBuild,
        out TweakVersionMatrixNativeResult result);

    internal static bool TryEvaluateTweakPolicy(
        in TweakPolicyNativeInput input,
        out TweakPolicyNativeEval eval)
    {
        eval = default;
        if (!IsAvailable || Version < TweakPolicyAbi)
            return false;
        try
        {
            return spanky_tweak_policy_evaluate(in input, out eval) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCheckTweakStaticCompatibility(
        string tweakId,
        int minWindowsBuild,
        int currentBuild,
        bool psMmAgent,
        out int status)
    {
        status = -1;
        if (tweakId is null || !IsAvailable || Version < TweakPolicyAbi)
            return false;
        try
        {
            int rc = spanky_tweak_compat_check_static(
                tweakId,
                minWindowsBuild,
                currentBuild,
                (byte)(psMmAgent ? 1 : 0));
            if (rc < 0) return false;
            status = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCheckTweakHardwareScope(
        string scope,
        string? gpuVendor,
        bool hasGpu,
        uint hwFlags,
        out int status)
    {
        status = -1;
        if (scope is null || !IsAvailable || Version < TweakPolicyAbi)
            return false;
        try
        {
            int rc = spanky_tweak_compat_check_hardware_scope(
                scope,
                gpuVendor,
                (byte)(hasGpu ? 1 : 0),
                hwFlags);
            if (rc < 0) return false;
            status = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCheckTweakVersionMatrix(
        int currentBuild,
        int minWindowsBuild,
        int testedThroughBuild,
        out TweakVersionMatrixNativeResult result)
    {
        result = default;
        if (!IsAvailable || Version < TweakPolicyAbi)
            return false;
        try
        {
            return spanky_tweak_version_matrix_check(
                currentBuild,
                minWindowsBuild,
                testedThroughBuild,
                out result) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
