using System;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

internal sealed partial class CpuTelemetrySelectionReducer : IDisposable
{

    private partial struct ManagedCpuTelemetrySelectionReducer
    {
        private void AddNonTemperatureKindPhase(SensorType kind, string hardware, string sensor, float value, bool isGpu)
        {
            if (isGpu) return;
            switch (kind)
            {
                case SensorType.Load when value >= 0 && value <= 100:
                {
                    int priority = CpuTemperatureService.ContainsAny(sensor, "CPU Total", "Total") ? 0 :
                        CpuTemperatureService.ContainsAny(sensor, "CPU", "Package") ? 1 : 2;
                    if (!_hasLoad || priority < _loadRank)
                    {
                        _load = new Reading(hardware, sensor, value);
                        _loadRank = priority;
                        _hasLoad = true;
                    }
                    break;
                }
                case SensorType.Clock when value > 100 && value < 10000:
                    if (CpuTemperatureService.ContainsAny(sensor, "Effective", "Core", "CPU"))
                    {
                        _clockSum += value;
                        _clockCount++;
                    }
                    break;
                case SensorType.Power when value > 0 && value < 1000:
                {
                    int priority = CpuTemperatureService.ContainsAny(sensor,
                        "Package", "CPU Package") ? 0 :
                        CpuTemperatureService.ContainsAny(sensor,
                            "PPT", "CPU", "Cores") ? 1 : 2;
                    if (!_hasPower || priority < _powerRank ||
                        (priority == 2 && _powerRank == 2 && value > _power.Value))
                    {
                        _power = new Reading(hardware, sensor, value);
                        _powerRank = priority;
                        _hasPower = true;
                    }
                    break;
                }
            }
        }
    }
}

