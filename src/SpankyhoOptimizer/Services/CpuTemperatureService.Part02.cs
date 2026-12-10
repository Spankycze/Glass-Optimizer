using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

public static partial class CpuTemperatureService
{
    public static GpuTelemetrySample ReadGpuTelemetry()
    {
        lock (Gate)
        {
            try
            {
                EnsureComputer();
                using var selection = new GpuTelemetrySelectionReducer();
                string? firstGpuName = null;
                foreach (IHardware hardware in _computer!.Hardware)
                {
                    if (!IsGpuHardware(hardware)) continue;
                    firstGpuName ??= hardware.Name;
                    UpdateTree(hardware);
                    CollectGpuSensorSelections(hardware, selection);
                }

                return selection.Build(firstGpuName);
            }
            catch (Exception ex)
            {
                LogService.Error("hardware", "GPU telemetry read failed", ex);
                return new GpuTelemetrySample(null, "GPU senzor nedostupný", "GPU", null);
            }
        }
    }

    private static void EnsureComputer()
    {
        if (_computer != null) return;

        bool fullHardware = !_cpuOnlyMode;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsMotherboardEnabled = fullHardware || _includeMotherboardSensors,
            IsControllerEnabled = fullHardware,
            IsGpuEnabled = fullHardware,
            IsMemoryEnabled = false,
            IsStorageEnabled = false,
            IsNetworkEnabled = false
        };
        try
        {
            _computer.Open();
        }
        catch when (_includeMotherboardSensors)
        {
            // Board chipset probing is optional. Never let it break the
            // previously working CPU/fan telemetry on this machine.
            try { _computer.Close(); } catch { }
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsMotherboardEnabled = false,
                IsControllerEnabled = false,
                IsGpuEnabled = false,
                IsMemoryEnabled = false,
                IsStorageEnabled = false,
                IsNetworkEnabled = false
            };
            _includeMotherboardSensors = false;
            _computer.Open();
        }
    }

    // GPU overview needs only temperature and load. Walk each native sensor
    // once in the original provider order, retaining only the priority
    // winners; the CPU/fan telemetry collector remains unchanged.
    private static void CollectGpuSensorSelections(
        IHardware hardware, GpuTelemetrySelectionReducer selection)
    {
        string hardwareName = hardware.Name;
        foreach (ISensor sensor in hardware.Sensors)
        {
            SensorType kind = sensor.SensorType;
            // Clocks, voltage and power are not displayed by Overview GPU
            // temperature/load meters. Skip their provider value getters.
            if (kind is not (SensorType.Temperature or SensorType.Load))
                continue;
            float? value = sensor.Value;
            if (value.HasValue)
                selection.Add(hardwareName, sensor.Name, kind, value.Value);
        }
        foreach (IHardware sub in hardware.SubHardware)
            CollectGpuSensorSelections(sub, selection);
    }

    private static void CollectCpuSensorSelections(
        IHardware hardware, CpuTelemetrySelectionReducer selection)
    {
        string hardwareName = hardware.Name;
        HardwareType type = hardware.HardwareType;
        ClassifyHardware(hardware, out bool isGpu, out bool isBoard);
        foreach (ISensor sensor in hardware.Sensors)
        {
            SensorType kind = sensor.SensorType;
            if (kind is not (SensorType.Temperature or SensorType.Load or
                SensorType.Clock or SensorType.Power))
                continue;
            float? value = sensor.Value;
            if (value.HasValue)
                selection.Add(hardwareName, sensor.Name, kind, value.Value,
                    isGpu, type == HardwareType.Cpu, isBoard,
                    _includeMotherboardSensors);
        }
        foreach (IHardware sub in hardware.SubHardware)
            CollectCpuSensorSelections(sub, selection);
    }

    // Failure-only snapshot collection for the existing missing-sensor report.
    internal static void CollectSensors(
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

    private static void ClassifyHardware(IHardware hardware, out bool isGpu, out bool isBoard)
    {
        HardwareType type = hardware.HardwareType;
        bool isGpuType = type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
        bool isMotherboardType = type == HardwareType.Motherboard;
        if (RustNativeCore.TryClassifySensorHardware(
            isGpuType,
            isMotherboardType,
            type.ToString(),
            hardware.Name,
            out isGpu,
            out isBoard))
        {
            return;
        }

        isGpu = isGpuType ||
            hardware.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
            hardware.Name.Contains("RTX", StringComparison.OrdinalIgnoreCase) ||
            hardware.Name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ||
            hardware.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase);
        isBoard = isMotherboardType ||
            string.Equals(type.ToString(), "SuperIO", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGpuHardware(IHardware hardware)
    {
        ClassifyHardware(hardware, out bool isGpu, out _);
        return isGpu;
    }

    // The CPU temperature bridge evaluates these fixed sensor-name priorities
    // every two seconds. Fixed arity avoids params-array, LINQ delegate and
    // enumerator allocations, retaining the exact ordinal-ignore-case order.
    internal static bool ContainsAny(string value, string a, string b) =>
        value.Contains(a, StringComparison.OrdinalIgnoreCase) ||
        value.Contains(b, StringComparison.OrdinalIgnoreCase);

    internal static bool ContainsAny(string value, string a, string b, string c) =>
        ContainsAny(value, a, b) ||
        value.Contains(c, StringComparison.OrdinalIgnoreCase);

    internal static bool ContainsAny(string value, string a, string b, string c, string d) =>
        ContainsAny(value, a, b, c) ||
        value.Contains(d, StringComparison.OrdinalIgnoreCase);

    private static void UpdateTree(IHardware hardware)
    {
        hardware.Update();
        foreach (IHardware sub in hardware.SubHardware)
            UpdateTree(sub);
    }

    public static void Dispose()
    {
        lock (Gate)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
    }
}
