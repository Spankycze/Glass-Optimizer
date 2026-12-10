using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

public static partial class CpuTemperatureService
{

    private static void EnsureComputerPhase()
    {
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
}
