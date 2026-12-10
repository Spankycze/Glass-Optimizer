using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class InterruptLatencyService
{

    private static DeviceInterruptState[] ReadDevicesPhase(IReadOnlyList<DeviceInfo> devices, CancellationToken token, System.Collections.Generic.List<DeviceInterruptState> result)
    {
        foreach (var device in devices)
        {
            token.ThrowIfCancellationRequested();
            if (!device.Present) continue;
            string? category = Classify(device);
            if (category == null) continue;

            string basePath = @"SYSTEM\CurrentControlSet\Enum\" + device.InstanceId +
                              @"\Device Parameters\Interrupt Management";
            bool? msi = null;
            int? policy = null;
            string mask = "Driver / Windows default";
            bool explicitMask = false;

            if (!RustNativeCore.TryProbeDeviceInterruptState(
                    device.InstanceId, out msi, out policy, out mask, out explicitMask))
            {
                try
                {
                    if (!TryReadMsiNative(basePath, out msi))
                    {
                        using var msiKey = Registry.LocalMachine.OpenSubKey(
                            basePath + @"\MessageSignaledInterruptProperties");
                        object? rawMsi = msiKey?.GetValue("MSISupported");
                        if (rawMsi != null) msi = Convert.ToInt32(rawMsi) != 0;
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("interrupt", "MSI read failed: " + device.InstanceId, ex);
                }

                try
                {
                    if (!TryReadAffinityNative(basePath, out policy, out mask, out explicitMask))
                    {
                        using var affinity = Registry.LocalMachine.OpenSubKey(basePath + @"\Affinity Policy");
                        object? rawPolicy = affinity?.GetValue("DevicePolicy");
                        if (rawPolicy != null) policy = Convert.ToInt32(rawPolicy);

                        object? rawMask = affinity?.GetValue("AssignmentSetOverride");
                        if (rawMask is byte[] bytes && bytes.Length > 0)
                        {
                            explicitMask = true;
                            mask = "0x" + string.Concat(bytes.Reverse().Select(x => x.ToString("X2")));
                        }
                        else if (rawMask != null)
                        {
                            string text = Convert.ToString(rawMask) ?? string.Empty;
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                explicitMask = true;
                                mask = text;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("interrupt", "Affinity read failed: " + device.InstanceId, ex);
                }
            }

            result.Add(new DeviceInterruptState(
                category,
                string.IsNullOrWhiteSpace(device.FriendlyName) ? device.InstanceId : device.FriendlyName,
                device.InstanceId,
                msi,
                policy,
                FormatPolicy(policy),
                mask,
                explicitMask));
        }

        return result
            .OrderBy(x => CategoryOrder(x.Category))
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(24)
            .ToArray();
    }
}
