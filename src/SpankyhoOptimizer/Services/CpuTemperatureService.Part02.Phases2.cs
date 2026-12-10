using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

public static partial class CpuTemperatureService
{

    internal static void CollectSensorsPhase(
        IHardware hardware,
        List<(IHardware Hardware, ISensor Sensor, float Value)> temperatures,
        List<(IHardware Hardware, ISensor Sensor, float Value)> loads,
        List<(IHardware Hardware, ISensor Sensor, float Value)> clocks,
        List<(IHardware Hardware, ISensor Sensor, float Value)> powers)
    {
        foreach (ISensor sensor in hardware.Sensors)
        {
            SensorType kind = sensor.SensorType;
            // CPU/fan telemetry consumes only these four sensor kinds. Skip
            // unrelated provider getters and read each eligible value once.
            if (kind is not (SensorType.Temperature or SensorType.Load or
                SensorType.Clock or SensorType.Power))
                continue;
            float? value = sensor.Value;
            if (!value.HasValue) continue;

            switch (kind)
            {
                case SensorType.Temperature:
                    temperatures.Add((hardware, sensor, value.Value));
                    break;
                case SensorType.Load:
                    loads.Add((hardware, sensor, value.Value));
                    break;
                case SensorType.Clock:
                    clocks.Add((hardware, sensor, value.Value));
                    break;
                case SensorType.Power:
                    powers.Add((hardware, sensor, value.Value));
                    break;
            }
        }

        foreach (IHardware sub in hardware.SubHardware)
            CollectSensors(sub, temperatures, loads, clocks, powers);
    }
}

