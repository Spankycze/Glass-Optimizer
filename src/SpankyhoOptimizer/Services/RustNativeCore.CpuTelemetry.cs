using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int CpuTelemetryAbi = 0x000D4500;
    private const uint MaxCpuTelemetryText = 32_768;

    internal sealed class CpuTelemetryReducerHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CpuTelemetryReducerHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            try
            {
                spanky_cpu_telemetry_destroy(handle);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CpuTelemetrySnapshot
    {
        internal double Celsius;
        internal double LoadPercent;
        internal double EffectiveClockMHz;
        internal double PackagePowerW;
        internal double MotherboardTempC;
        internal uint HasTemperature;
        internal uint HasLoad;
        internal uint HasPower;
        internal uint HasBoard;
        internal IntPtr TemperatureSensor;
        internal uint TemperatureSensorLength;
        internal IntPtr CpuName;
        internal uint CpuNameLength;
        internal IntPtr MotherboardSensor;
        internal uint MotherboardSensorLength;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern CpuTelemetryReducerHandle spanky_cpu_telemetry_create();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_cpu_telemetry_destroy(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_cpu_telemetry_add(
        CpuTelemetryReducerHandle handle, uint kind, float value, uint flags,
        [MarshalAs(UnmanagedType.LPWStr)] string hardware, uint hardwareLength,
        [MarshalAs(UnmanagedType.LPWStr)] string sensor, uint sensorLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_cpu_telemetry_build(
        CpuTelemetryReducerHandle handle, out CpuTelemetrySnapshot snapshot);

    internal static CpuTelemetryReducerHandle? CreateCpuTelemetryReducer()
    {
        if (!IsAvailable || Version < CpuTelemetryAbi)
            return null;
        try
        {
            var handle = spanky_cpu_telemetry_create();
            return handle.IsInvalid ? null : handle;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return null;
        }
    }

    internal static bool AddCpuTelemetry(CpuTelemetryReducerHandle handle,
        uint kind, float value, uint flags, string hardware, string sensor)
    {
        if (handle.IsInvalid || kind > 3 || flags > 15 ||
            hardware.Length > MaxCpuTelemetryText || sensor.Length > MaxCpuTelemetryText)
            return false;
        try
        {
            return spanky_cpu_telemetry_add(handle, kind, value, flags,
                hardware, (uint)hardware.Length, sensor, (uint)sensor.Length) == 1;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryBuildCpuTelemetry(CpuTelemetryReducerHandle handle,
        out CpuTemperatureService.CpuTelemetrySample sample)
    {
        sample = default!;
        if (handle.IsInvalid)
            return false;
        CpuTelemetrySnapshot snapshot;
        try
        {
            if (spanky_cpu_telemetry_build(handle, out snapshot) != 1)
                return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }

        if (snapshot.HasTemperature > 1 || snapshot.HasLoad > 1 ||
            snapshot.HasPower > 1 || snapshot.HasBoard > 1 ||
            !ValidCpuTelemetryNumber(snapshot.Celsius, snapshot.HasTemperature) ||
            !ValidCpuTelemetryNumber(snapshot.LoadPercent, snapshot.HasLoad) ||
            !ValidCpuTelemetryNumber(snapshot.PackagePowerW, snapshot.HasPower) ||
            !ValidCpuTelemetryNumber(snapshot.MotherboardTempC, snapshot.HasBoard) ||
            (snapshot.HasBoard == 0 && snapshot.MotherboardSensor != IntPtr.Zero) ||
            (snapshot.HasBoard == 0 && snapshot.MotherboardSensorLength != 0) ||
            (!double.IsNaN(snapshot.EffectiveClockMHz) &&
                !double.IsFinite(snapshot.EffectiveClockMHz)))
            return false;

        if (!TryReadCpuTelemetryText(snapshot.TemperatureSensor,
                snapshot.TemperatureSensorLength, false, out string temperatureSensor) ||
            !TryReadCpuTelemetryText(snapshot.CpuName, snapshot.CpuNameLength,
                false, out string cpuName) ||
            !TryReadCpuTelemetryText(snapshot.MotherboardSensor,
                snapshot.MotherboardSensorLength, snapshot.HasBoard == 0,
                out string motherboardSensor))
            return false;

        sample = new CpuTemperatureService.CpuTelemetrySample(
            snapshot.HasTemperature == 1 ? snapshot.Celsius : null,
            temperatureSensor,
            cpuName,
            snapshot.HasLoad == 1 ? snapshot.LoadPercent : null,
            double.IsNaN(snapshot.EffectiveClockMHz) ? null : snapshot.EffectiveClockMHz,
            snapshot.HasPower == 1 ? snapshot.PackagePowerW : null,
            snapshot.HasBoard == 1 ? snapshot.MotherboardTempC : null,
            snapshot.HasBoard == 1 ? motherboardSensor : null);
        return true;
    }

    private static bool ValidCpuTelemetryNumber(double value, uint present) =>
        present == 1 ? double.IsFinite(value) : double.IsNaN(value);

    private static bool TryReadCpuTelemetryText(IntPtr pointer, uint length,
        bool allowNull, out string text)
    {
        text = string.Empty;
        if (length > MaxCpuTelemetryText)
            return false;
        if (length == 0)
            return pointer != IntPtr.Zero || allowNull;
        if (pointer == IntPtr.Zero)
            return false;
        text = Marshal.PtrToStringUni(pointer, checked((int)length)) ?? string.Empty;
        return true;
    }
}
