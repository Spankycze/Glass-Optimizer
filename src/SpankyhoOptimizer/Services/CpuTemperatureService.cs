using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

public static partial class CpuTemperatureService
{
    private static readonly object Gate = new();
    private static Computer? _computer;
    private static bool _cpuOnlyMode;
    private static bool _includeMotherboardSensors;
    private static DateTime _lastMissingTemperatureLogUtc = DateTime.MinValue;
    private static bool _temperatureSensorMissing;

    public sealed record CpuTemperatureSample(double? Celsius, string Sensor, string CpuName);

    public sealed record CpuTelemetrySample(
        double? Celsius,
        string TemperatureSensor,
        string CpuName,
        double? LoadPercent,
        double? EffectiveClockMHz,
        double? PackagePowerW,
        double? MotherboardTempC = null,
        string? MotherboardSensor = null);

    public sealed record GpuTelemetrySample(
        double? Celsius,
        string TemperatureSensor,
        string GpuName,
        double? LoadPercent);

    public static CpuTemperatureSample Read()
    {
        CpuTelemetrySample sample = ReadTelemetry();
        return new CpuTemperatureSample(sample.Celsius, sample.TemperatureSensor, sample.CpuName);
    }

    // The privileged bridge can read board temperatures without probing
    // GPUs, storage or USB controllers on its two-second CPU telemetry loop.
    public static void ConfigureCpuAndMotherboardMode()
    {
        lock (Gate)
        {
            if (_computer == null)
            {
                _cpuOnlyMode = true;
                _includeMotherboardSensors = true;
            }
        }
    }

    public static CpuTelemetrySample ReadTelemetry()
    {
        lock (Gate)
        {
            try
            {
                var (snapshot, hasCpuTemperature) = ReadTelemetryCollectPhase();
                return ReadTelemetryMissingLogPhase(snapshot, hasCpuTemperature);
            }
            catch (Exception ex)
            {
                LogService.Error("hardware", "CPU telemetry read failed", ex);
                return new CpuTelemetrySample(
                    null,
                    "CPU senzor nedostupný",
                    "CPU",
                    null,
                    null,
                    null);
            }
        }
    }


}
