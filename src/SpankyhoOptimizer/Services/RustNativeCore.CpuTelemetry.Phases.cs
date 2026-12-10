using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryBuildCpuTelemetryPhase(CpuTelemetryReducerHandle handle,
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
}

