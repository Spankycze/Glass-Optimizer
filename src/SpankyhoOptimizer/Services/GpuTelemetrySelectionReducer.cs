using System;
using LibreHardwareMonitor.Hardware;

namespace SpankyhoOptimizer.Services;

// Streaming selection of the same first-priority GPU temperature/load sensors
// used by the original list/LINQ path, without retaining every sensor reading.
internal sealed class GpuTelemetrySelectionReducer : IDisposable
{
    private readonly object _gate = new();
    private ManagedGpuTelemetrySelectionReducer _managed;
    private RustNativeCore.GpuTelemetryReducerHandle? _native;
    private bool _nativeValid;
    private bool _disposed;

    internal GpuTelemetrySelectionReducer()
    {
        _native = RustNativeCore.CreateGpuTelemetryReducer();
        _nativeValid = _native is not null;
    }

    internal void Add(string hardware, string sensor, SensorType kind, float value)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            uint nativeKind = kind switch
            {
                SensorType.Temperature => 0,
                SensorType.Load => 1,
                _ => uint.MaxValue
            };
            if (nativeKind == uint.MaxValue)
                return;

            if (_native is not null)
            {
                // A failed native sample must never be published as a partial managed mix.
                if (!_nativeValid || !RustNativeCore.AddGpuTelemetry(
                        _native, nativeKind, value, hardware, sensor))
                {
                    _nativeValid = false;
                    throw new InvalidOperationException("Native GPU telemetry reduction failed.");
                }
                return;
            }

            _managed.Add(hardware, sensor, kind, value);
        }
    }

    internal CpuTemperatureService.GpuTelemetrySample Build(string? firstGpuName)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_native is not null)
            {
                if (!_nativeValid || !RustNativeCore.TryBuildGpuTelemetry(
                        _native, firstGpuName, out var sample))
                {
                    _nativeValid = false;
                    throw new InvalidOperationException("Native GPU telemetry snapshot failed.");
                }
                return sample;
            }

            return _managed.Build(firstGpuName);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _nativeValid = false;
            _native?.Dispose();
            _native = null;
        }
    }

    private readonly record struct Reading(string HardwareName, string SensorName, float Value);

    // Used only when the installed NativeCore does not provide the reducer ABI.
    private struct ManagedGpuTelemetrySelectionReducer
    {
        private Reading _coreTemp, _hotTemp, _hottestTemp, _coreLoad, _highestLoad;
        private bool _hasCoreTemp, _hasHotTemp, _hasHottestTemp, _hasCoreLoad, _hasHighestLoad;

        internal void Add(string hardware, string sensor, SensorType kind, float value)
        {
            if (kind == SensorType.Temperature && value > 5 && value < 150)
            {
                var reading = new Reading(hardware, sensor, value);
                if (!_hasHottestTemp || value > _hottestTemp.Value)
                {
                    _hottestTemp = reading;
                    _hasHottestTemp = true;
                }
                if (!_hasCoreTemp && (sensor.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                      sensor.Contains("Core", StringComparison.OrdinalIgnoreCase)))
                {
                    _coreTemp = reading;
                    _hasCoreTemp = true;
                }
                if (!_hasHotTemp && (sensor.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
                                     sensor.Contains("Hotspot", StringComparison.OrdinalIgnoreCase)))
                {
                    _hotTemp = reading;
                    _hasHotTemp = true;
                }
            }
            else if (kind == SensorType.Load && value >= 0 && value <= 100)
            {
                var reading = new Reading(hardware, sensor, value);
                if (!_hasHighestLoad || value > _highestLoad.Value)
                {
                    _highestLoad = reading;
                    _hasHighestLoad = true;
                }
                if (!_hasCoreLoad && (sensor.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                      sensor.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                      sensor.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)))
                {
                    _coreLoad = reading;
                    _hasCoreLoad = true;
                }
            }
        }

        internal CpuTemperatureService.GpuTelemetrySample Build(string? firstGpuName)
        {
            Reading temp = _hasCoreTemp ? _coreTemp : _hasHotTemp ? _hotTemp : _hottestTemp;
            Reading load = _hasCoreLoad ? _coreLoad : _highestLoad;
            bool hasTemp = _hasCoreTemp || _hasHotTemp || _hasHottestTemp;
            bool hasLoad = _hasCoreLoad || _hasHighestLoad;
            return new CpuTemperatureService.GpuTelemetrySample(
                hasTemp ? Math.Round(temp.Value, 1) : null,
                hasTemp ? temp.SensorName : "GPU senzor nedostupný",
                (hasTemp ? temp.HardwareName : null) ??
                    (hasLoad ? load.HardwareName : null) ?? firstGpuName ?? "GPU",
                hasLoad ? Math.Round(load.Value, 1) : null);
        }
    }
}
