using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

// GPU-only read-only NVAPI telemetry, using the system-installed NVIDIA driver.
// Prefer this to NVML's larger native footprint on supported adapters. Both
// legacy NVML and Windows PDH remain fallback providers if anything fails.
// All unsafe-by-contract unmanaged calls are isolated behind validated ABI
// versions, a stable NVIDIA device handle and a single lock.
internal static partial class GpuNvapiUsageService
{
    private const int BufferBytes = 256;
    private const int DynamicPstatesBytes = 72; // 2x uint + 8x {uint present,uint percent}
    private const int ThermalSettingsBytes = 68; // 2x uint + 3x {5x int}
    private const int NvapiVersion1 = 0x10000;
    private const int NvapiVersion2 = 0x20000;

    private static readonly object Gate = new();
    private static readonly byte[] EmptyBuffer = new byte[BufferBytes];
    private static bool _probed;
    private static bool _ready;
    private static long _lastProbeTicks;
    private static int _failures;
    private static nint _nativeLibrary;
    private static nint _deviceHandle;
    private static nint _buffer;
    private static NvUnload? _unload;
    private static NvDynamicPstates? _getDynamicPstates;
    private static NvThermalSettings? _getThermalSettings;

    // A driver can recover without requiring an application restart. Cooldown
    // is monotonic and applies to both missing and temporarily failing NVAPI.
    private static bool MayProbe()
    {
        long now = Stopwatch.GetTimestamp();
        if (RustNativeCore.TryNvapiMayProbe(_probed, now, _lastProbeTicks, Stopwatch.Frequency, out bool mayProbe))
            return mayProbe;

        return !_probed || _lastProbeTicks <= 0 ||
            now < _lastProbeTicks ||
            now - _lastProbeTicks >= Stopwatch.Frequency * 60L;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint NvQueryInterface(uint apiId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvInitialize();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvUnload();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvEnumPhysicalGpus(nint handles, out uint gpuCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvDynamicPstates(nint gpu, nint info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvThermalSettings(nint gpu, uint sensorIndex, nint info);

    private static bool EnsureReady()
    {
        if (_ready) return true;
        if (!MayProbe()) return false;

        _probed = true;
        _lastProbeTicks = Stopwatch.GetTimestamp();
        return EnsureReadyPhase();
    }

    internal static double? TryRead()
    {
        return TryReadPhase();
    }

    internal static double? TryReadTemperature()
    {
        return TryReadTemperaturePhase();
    }

    private static void RecordFailureAndRetireIfNeeded()
    {
        if (RustNativeCore.TryNvapiRecordFailure(_failures, out bool shouldRetire, out int nextFailures))
        {
            _failures = nextFailures;
            if (shouldRetire)
            {
                ResetNative();
                _lastProbeTicks = Stopwatch.GetTimestamp();
            }
            return;
        }

        if (++_failures >= 3)
        {
            ResetNative();
            _lastProbeTicks = Stopwatch.GetTimestamp();
        }
    }

    // Only ever accessed under Gate. Dispose is a no-op for unsupported devices.
    private static void ResetNative()
    {
        _ready = false;
        _deviceHandle = 0;
        _getDynamicPstates = null;
        _getThermalSettings = null;
        _failures = 0;
        if (_buffer != 0)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = 0;
        }
        if (_unload != null)
        {
            try { _ = _unload(); }
            catch (Exception ex) when (ex is SEHException or InvalidOperationException) { }
            _unload = null;
        }
        if (_nativeLibrary != 0)
        {
            NativeLibrary.Free(_nativeLibrary);
            _nativeLibrary = 0;
        }
    }

    internal static void Dispose()
    {
        lock (Gate)
        {
            ResetNative();
            _probed = false;
            _lastProbeTicks = 0;
        }
    }

    // Pure policy contract: ABI offsets and versions taken from NVIDIA's
    // public SDK. No GPU initialization in normal QA smoke.
    internal static string RunInteropPolicySmoke()
    {
        bool policyValid = RustNativeCore.TryNvapiValidateAbiPolicy(
            BufferBytes,
            DynamicPstatesBytes,
            NvapiVersion1,
            ThermalSettingsBytes,
            NvapiVersion2,
            out bool nativeValid)
            ? nativeValid
            : (DynamicPstatesBytes | NvapiVersion1) == 0x10048 &&
              (ThermalSettingsBytes | NvapiVersion2) == 0x20044 &&
              BufferBytes >= Math.Max(DynamicPstatesBytes, ThermalSettingsBytes);
        if (!policyValid)
            throw new InvalidOperationException("NVAPI ABI layout/version policy changed.");
        return "GPU_NVAPI_INTEROP_POLICY_SMOKE_OK pstateV1=72 thermalV2=68 readOnly=true fallback=nvml-pdh";
    }
}
