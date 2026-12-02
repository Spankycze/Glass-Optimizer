using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int GpuTelemetryAbi = 0x000D4700;
    private const uint MaxGpuTelemetryText = 32_768;

    internal sealed class GpuTelemetryReducerHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public GpuTelemetryReducerHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_gpu_telemetry_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GpuTelemetrySnapshot
    {
        internal double Celsius;
        internal double LoadPercent;
        internal uint HasTemperature;
        internal uint HasLoad;
        internal IntPtr TemperatureSensor;
        internal uint TemperatureSensorLength;
        internal IntPtr GpuName;
        internal uint GpuNameLength;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern GpuTelemetryReducerHandle spanky_gpu_telemetry_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_gpu_telemetry_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_gpu_telemetry_add(
        GpuTelemetryReducerHandle handle, uint kind, float value,
        [MarshalAs(UnmanagedType.LPWStr)] string hardware, uint hardwareLength,
        [MarshalAs(UnmanagedType.LPWStr)] string sensor, uint sensorLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_gpu_telemetry_build(
        GpuTelemetryReducerHandle handle, out GpuTelemetrySnapshot snapshot,
        [MarshalAs(UnmanagedType.LPWStr)] string? firstGpuName, uint firstGpuNameLength,
        byte hasFirstGpuName);

    internal static GpuTelemetryReducerHandle? CreateGpuTelemetryReducer()
    {
        if (!IsAvailable || Version < GpuTelemetryAbi)
            return null;
        try
        {
            var handle = spanky_gpu_telemetry_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return null;
        }
    }

    internal static bool AddGpuTelemetry(GpuTelemetryReducerHandle handle,
        uint kind, float value, string hardware, string sensor)
    {
        if (handle.IsInvalid || kind > 1 ||
            hardware.Length > MaxGpuTelemetryText || sensor.Length > MaxGpuTelemetryText)
            return false;
        try
        {
            return spanky_gpu_telemetry_add(handle, kind, value,
                hardware, (uint)hardware.Length, sensor, (uint)sensor.Length) == 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryBuildGpuTelemetry(GpuTelemetryReducerHandle handle,
        string? firstGpuName, out CpuTemperatureService.GpuTelemetrySample sample)
    {
        sample = default!;
        if (handle.IsInvalid)
            return false;
        GpuTelemetrySnapshot snapshot;
        try
        {
            int status = spanky_gpu_telemetry_build(handle, out snapshot,
                firstGpuName, (uint)(firstGpuName?.Length ?? 0),
                firstGpuName is null ? (byte)0 : (byte)1);
            if (status != 1)
                return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }

        if (snapshot.HasTemperature > 1 || snapshot.HasLoad > 1 ||
            !ValidGpuTelemetryNumber(snapshot.Celsius, snapshot.HasTemperature) ||
            !ValidGpuTelemetryNumber(snapshot.LoadPercent, snapshot.HasLoad) ||
            !TryReadGpuTelemetryText(snapshot.TemperatureSensor,
                snapshot.TemperatureSensorLength, false, out string temperatureSensor) ||
            !TryReadGpuTelemetryText(snapshot.GpuName,
                snapshot.GpuNameLength, false, out string gpuName))
            return false;

        sample = new CpuTemperatureService.GpuTelemetrySample(
            snapshot.HasTemperature == 1 ? snapshot.Celsius : null,
            temperatureSensor,
            gpuName,
            snapshot.HasLoad == 1 ? snapshot.LoadPercent : null);
        return true;
    }

    private static bool ValidGpuTelemetryNumber(double value, uint present) =>
        present == 1 ? double.IsFinite(value) : double.IsNaN(value);

    private static bool TryReadGpuTelemetryText(IntPtr pointer, uint length,
        bool allowNull, out string text)
    {
        text = string.Empty;
        if (length > MaxGpuTelemetryText)
            return false;
        if (length == 0)
            return pointer != IntPtr.Zero || allowNull;
        if (pointer == IntPtr.Zero)
            return false;
        text = Marshal.PtrToStringUni(pointer, checked((int)length)) ?? string.Empty;
        return true;
    }
}
