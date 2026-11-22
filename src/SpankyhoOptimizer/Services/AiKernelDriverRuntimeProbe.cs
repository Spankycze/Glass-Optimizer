using System;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Read-only SCM probe at the final mutation boundary. Missing/failed driver
/// enumeration is unknown demand, never proof of inactivity.
/// </summary>
internal static class AiKernelDriverRuntimeProbe
{
    internal static string? BlockReason(string serviceName)
    {
        try
        {
            var devices = RustNativeCore.TryGetDriverStatusSnapshot();
            if (devices == null) return "driver SCM state unavailable";
            if (devices.TryGetValue(serviceName, out var status))
                return AiDriverAutomationPolicy.LiveDriverBlockReason(discovered: true, status);
            return AiDriverAutomationPolicy.LiveDriverBlockReason(
                discovered: false, ServiceControllerStatus.Stopped);
        }
        catch (Exception)
        {
            // Inability to inspect SCM state must not grant a driver write.
            return "driver SCM state unavailable";
        }
    }
}
