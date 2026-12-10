using System;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

internal sealed partial class CpuTelemetrySelectionReducer : IDisposable
{

    private partial struct ManagedCpuTelemetrySelectionReducer
    {
    internal void AddPhase(string hardware, string sensor, SensorType kind, float value,
        bool isGpu, bool isCpu, bool isBoard, bool cpuTempStrict)
        {
            if (kind == SensorType.Load && _firstRawLoadHardware == null)
                _firstRawLoadHardware = hardware;
            if (kind == SensorType.Clock && _firstRawClockHardware == null)
                _firstRawClockHardware = hardware;

            if (kind == SensorType.Temperature)
            {
                if (isBoard && value > 5 && value < 125)
                {
                    int rank = CpuTemperatureService.ContainsAny(sensor,
                        "System", "Motherboard", "Ambient", "T_Sensor") ? 0 :
                        CpuTemperatureService.ContainsAny(sensor,
                            "Chipset", "PCH", "VRM") ? 1 : 2;
                    if (rank < 2 && (!_hasBoard || rank < _boardRank))
                    {
                        _board = new Reading(hardware, sensor, value);
                        _boardRank = rank;
                        _hasBoard = true;
                    }
                }

                if (isGpu || !(value > 5 && value < 150) || (cpuTempStrict && !isCpu))
                    return;

                int priority = CpuTemperatureService.ContainsAny(sensor,
                    "Tctl/Tdie", "Tdie", "CPU Package", "Package") ? 0 :
                    CpuTemperatureService.ContainsAny(sensor,
                        "CPU", "Core", "CCD") ? 1 :
                    CpuTemperatureService.ContainsAny(hardware, "CPU", "Ryzen") ? 2 : 3;
                if (!_hasTemp || priority < _tempRank ||
                    (priority == 3 && _tempRank == 3 && value > _temp.Value))
                {
                    _temp = new Reading(hardware, sensor, value);
                    _tempRank = priority;
                    _hasTemp = true;
                }
                return;
            }

            AddNonTemperatureKindPhase(kind, hardware, sensor, value, isGpu);
        }
    }
}

