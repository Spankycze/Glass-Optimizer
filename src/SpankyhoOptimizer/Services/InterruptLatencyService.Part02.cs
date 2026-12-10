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
    private static async Task RestartDeviceAsync(string instanceId, CancellationToken token)
    {
        var result = await ProcessRunner.RunAsync(
            "pnputil.exe",
            $"/restart-device \"{instanceId}\"",
            TimeSpan.FromSeconds(35),
            token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException("pnputil /restart-device selhal: " + (result.StdErr + " " + result.StdOut).Trim());
    }

    private static string AffinityRegistryPath(string instanceId) =>
        @"SYSTEM\CurrentControlSet\Enum\" + instanceId +
        @"\Device Parameters\Interrupt Management\Affinity Policy";

    private static AffinityBackup[] LoadBackups()
    {
        lock (BackupFileGate)
        {
            try
            {
                if (!File.Exists(BackupPath)) return Array.Empty<AffinityBackup>();
                return JsonSerializer.Deserialize<AffinityBackup[]>(File.ReadAllText(BackupPath))
                       ?? Array.Empty<AffinityBackup>();
            }
            catch (Exception ex)
            {
                LogService.Error("interrupt", "Affinity backup load failed", ex);
                return Array.Empty<AffinityBackup>();
            }
        }
    }

    private static void SaveBackup(AffinityBackup backup)
    {
        lock (BackupFileGate)
        {
            var list = LoadBackups()
                .Where(x => !x.InstanceId.Equals(backup.InstanceId, StringComparison.OrdinalIgnoreCase))
                .Append(backup)
                .ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
            AtomicFileService.WriteText(
                BackupPath,
                JsonSerializer.Serialize(list, IndentedJson));
        }
    }

    private static void RemoveBackup(string instanceId)
    {
        lock (BackupFileGate)
        {
            var list = LoadBackups()
                .Where(x => !x.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (list.Length == 0)
            {
                if (File.Exists(BackupPath)) File.Delete(BackupPath);
                return;
            }
            AtomicFileService.WriteText(
                BackupPath,
                JsonSerializer.Serialize(list, IndentedJson));
        }
    }

    private static DeviceInterruptState[] ReadDevices(
        IReadOnlyList<DeviceInfo> devices,
        CancellationToken token)
    {
        var result = new List<DeviceInterruptState>();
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

    private static bool TryReadMsiNative(string basePath, out bool? msi)
    {
        msi = null;
        var snapshot = RustNativeCore.TryReadRegistryValues(
            RegistryHive.LocalMachine, RegistryView.Default,
            basePath + @"\MessageSignaledInterruptProperties", MsiValueNames);
        if (snapshot is null) return false;
        if (!snapshot.Value.KeyPresent || !snapshot.Value.Values[0].Present) return true;
        msi = Convert.ToInt32(snapshot.Value.Values[0].Value) != 0;
        return true;
    }

    private static bool TryReadAffinityNative(
        string basePath, out int? policy, out string mask, out bool explicitMask)
    {
        policy = null;
        mask = "Driver / Windows default";
        explicitMask = false;
        var snapshot = RustNativeCore.TryReadRegistryValues(
            RegistryHive.LocalMachine, RegistryView.Default,
            basePath + @"\Affinity Policy", AffinityValueNames);
        if (snapshot is null) return false;
        if (!snapshot.Value.KeyPresent) return true;

        var policyValue = snapshot.Value.Values[0];
        if (policyValue.Present)
            policy = Convert.ToInt32(policyValue.Value);

        var maskValue = snapshot.Value.Values[1];
        if (maskValue.Present)
        {
            if (maskValue.Value is byte[] bytes && bytes.Length > 0)
            {
                explicitMask = true;
                mask = "0x" + string.Concat(bytes.Reverse().Select(x => x.ToString("X2")));
            }
            else
            {
                string text = Convert.ToString(maskValue.Value) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    explicitMask = true;
                    mask = text;
                }
            }
        }
        return true;
    }

    private static string? Classify(DeviceInfo device)
    {
        if (RustNativeCore.TryClassifyInterruptDevice(
                device.Class, device.FriendlyName, out string native))
            return native.Length == 0 ? null : native;
        string cls = device.Class ?? string.Empty;
        string name = device.FriendlyName ?? string.Empty;
        if (cls.Equals("Display", StringComparison.OrdinalIgnoreCase)) return "GPU";
        if (cls.Equals("Net", StringComparison.OrdinalIgnoreCase)) return "NIC";
        if (name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("NVM Express", StringComparison.OrdinalIgnoreCase) ||
            cls.Equals("SCSIAdapter", StringComparison.OrdinalIgnoreCase))
            return "NVMe / Storage";
        if (name.Contains("USB", StringComparison.OrdinalIgnoreCase) &&
            name.Contains("Controller", StringComparison.OrdinalIgnoreCase))
            return "USB Controller";
        return null;
    }

    private static int CategoryOrder(string category) => category switch
    {
        "GPU" => 0,
        "NIC" => 1,
        "NVMe / Storage" => 2,
        "USB Controller" => 3,
        _ => 9
    };

    private static string FormatPolicy(int? policy)
    {
        if (RustNativeCore.TryFormatInterruptPolicy(policy, out string native)) return native;
        return policy switch
        {
            null => "Windows / driver default",
            0 => "Machine default",
            1 => "All close processors",
            2 => "One close processor",
            3 => "All processors",
            4 => "Specified processors",
            5 => "Spread messages across processors",
            _ => "Policy " + policy
        };
    }
}
