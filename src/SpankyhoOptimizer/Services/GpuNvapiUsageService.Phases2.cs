using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class GpuNvapiUsageService
{

    internal static double? TryReadTemperaturePhase()
    {
        lock (Gate)
        {
            if (!EnsureReady() || _getThermalSettings == null) return null;
            try
            {
                Marshal.Copy(EmptyBuffer, 0, _buffer, BufferBytes);
                Marshal.WriteInt32(_buffer, ThermalSettingsBytes | NvapiVersion2);
                int status = _getThermalSettings(_deviceHandle, 0, _buffer);
                if (RustNativeCore.TryNvapiParseThermalTemperature(
                    status, _buffer, BufferBytes, out bool nativeValid, out int nativeTemp))
                {
                    if (nativeValid)
                    {
                        _failures = 0;
                        return nativeTemp;
                    }
                }
                else if (status == 0 &&
                    Marshal.ReadInt32(_buffer, 4) is > 0 and <= 3 &&
                    (Marshal.ReadInt32(_buffer, 24) & 1) != 0) // GPU, not VRAM/PSU
                {
                    int temperature = Marshal.ReadInt32(_buffer, 20);
                    if (temperature is > 5 and < 150)
                    {
                        _failures = 0;
                        return temperature;
                    }
                }
            }
            catch (Exception ex) when (ex is SEHException or InvalidOperationException)
            {
            }
            // The overview temperature poll can be the only active NVAPI consumer
            // (tray without the adaptive sampler), so it has to retire an
            // invalidated handle itself instead of waiting for TryRead.
            RecordFailureAndRetireIfNeeded();
            return null;
        }
    }
}

