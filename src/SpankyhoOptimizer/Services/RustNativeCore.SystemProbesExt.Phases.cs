using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryProbeDeviceInterruptStatePhase(
        string instanceId,
        out bool? msiSupported,
        out int? devicePolicy,
        out string maskText,
        out bool hasExplicitMask)
    {
        msiSupported = null;
        devicePolicy = null;
        maskText = "Driver / Windows default";
        hasExplicitMask = false;

        if (string.IsNullOrWhiteSpace(instanceId) || !IsAvailable || Version < SystemProbesExtAbi)
            return false;
        try
        {
            byte[] buffer = new byte[256];
            int rc = spanky_interrupt_probe_device(
                instanceId, out var probe, buffer, (nuint)buffer.Length, out nuint len);
            if (rc != 1) return false;

            if (len > (nuint)buffer.Length && len <= 4096)
            {
                buffer = new byte[(int)len];
                rc = spanky_interrupt_probe_device(
                    instanceId, out probe, buffer, (nuint)buffer.Length, out len);
                if (rc != 1) return false;
            }

            if (probe.HasMsi != 0) msiSupported = probe.MsiSupported != 0;
            if (probe.HasDevicePolicy != 0) devicePolicy = probe.DevicePolicy;
            if (probe.HasExplicitMask != 0 && len > 0)
            {
                int copyLen = (int)Math.Min((ulong)len, (ulong)buffer.Length);
                string decoded = Encoding.UTF8.GetString(buffer, 0, copyLen);
                if (!string.IsNullOrWhiteSpace(decoded))
                {
                    hasExplicitMask = true;
                    maskText = decoded;
                }
            }
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

