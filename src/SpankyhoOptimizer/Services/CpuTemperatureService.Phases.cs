using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

public static partial class CpuTemperatureService
{

    private static (CpuTelemetrySample Snapshot, bool HasCpuTemperature) ReadTelemetryCollectPhase()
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
        return (snapshot, selection.HasCpuTemperature);
    }

    private static CpuTelemetrySample ReadTelemetryMissingLogPhase(CpuTelemetrySample snapshot, bool hasCpuTemperature)
    {
                DateTime now = DateTime.UtcNow;
                int tempTransitionAction;
                if (RustNativeCore.TryEvalMissingCpuTempTransition(
                    hasCpuTemperature,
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
                else if (!hasCpuTemperature)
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
}

