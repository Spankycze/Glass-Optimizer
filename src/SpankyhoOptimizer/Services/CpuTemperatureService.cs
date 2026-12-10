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
                EnsureComputer();

                // The privileged bridge runs this every two seconds.
                // Stream all four telemetry kinds into fixed-size winners in
                // provider order; no per-tick sensor Lists, LINQ arrays or
                // repeated provider value reads. The Gate still serializes
                // LibreHardwareMonitor and fan temperature safety.
                using var selection = new CpuTelemetrySelectionReducer();
                foreach (IHardware hardware in _computer!.Hardware)
                {
                    UpdateTree(hardware);
                    CollectCpuSensorSelections(hardware, selection);
                }
                CpuTelemetrySample snapshot = selection.Build();

                DateTime now = DateTime.UtcNow;
                int tempTransitionAction;
                if (RustNativeCore.TryEvalMissingCpuTempTransition(
                    selection.HasCpuTemperature,
                    _temperatureSensorMissing,
                    now,
                    _lastMissingTemperatureLogUtc,
                    out int nativeAction,
                    out bool nextMissing,
                    out DateTime nextLastLogUtc))
                {
                    _temperatureSensorMissing = nextMissing;
                    _lastMissingTemperatureLogUtc = nextLastLogUtc;
                    tempTransitionAction = nativeAction;
                }
                else if (!selection.HasCpuTemperature)
                {
                    _temperatureSensorMissing = true;
                    if (HardwareTelemetryLogPolicy.ShouldLogMissingSensor(now, _lastMissingTemperatureLogUtc))
                    {
                        _lastMissingTemperatureLogUtc = now;
                        tempTransitionAction = RustNativeCore.SensorTempActionLogMissing;
                    }
                    else
                    {
                        tempTransitionAction = RustNativeCore.SensorTempActionNone;
                    }
                }
                else if (_temperatureSensorMissing)
                {
                    _temperatureSensorMissing = false;
                    _lastMissingTemperatureLogUtc = DateTime.MinValue;
                    tempTransitionAction = RustNativeCore.SensorTempActionLogRecovered;
                }
                else
                {
                    tempTransitionAction = RustNativeCore.SensorTempActionNone;
                }

                if (tempTransitionAction == RustNativeCore.SensorTempActionLogMissing)
                {
                    // Preserve sensor-failure evidence, but allocate a
                    // full dump ONLY if the CPU temperature is missing.
                    var temperatures = new List<(IHardware Hardware, ISensor Sensor, float Value)>();
                    var loads = new List<(IHardware Hardware, ISensor Sensor, float Value)>();
                    var clocks = new List<(IHardware Hardware, ISensor Sensor, float Value)>();
                    var powers = new List<(IHardware Hardware, ISensor Sensor, float Value)>();
                    foreach (IHardware hardware in _computer.Hardware)
                        CollectSensors(hardware, temperatures, loads, clocks, powers);
                    string dump = string.Join(" | ", temperatures
                        .Take(24)
                        .Select(x => $"{x.Hardware.Name}/{x.Sensor.Name}={x.Value:0.0}"));
                    LogService.Info("hardware",
                        $"CPU_TEMP_NO_VALID_SENSOR count={temperatures.Count} sensors={dump}");
                }
                else if (tempTransitionAction == RustNativeCore.SensorTempActionLogRecovered)
                {
                    LogService.Info("hardware",
                        $"CPU_TEMP_SENSOR_RECOVERED sensor={snapshot.TemperatureSensor} value={snapshot.Celsius:0.0}");
                }

                return snapshot;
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
