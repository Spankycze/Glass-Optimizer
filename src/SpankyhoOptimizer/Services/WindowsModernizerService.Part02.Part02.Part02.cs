using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{
    public static async Task RestoreVendorIdleAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-vendor-restore", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
            }
            else
            {
                var localBackup = LoadBackup();
                var localServiceKeys = localBackup.Values.Keys
                    .Where(k => k.StartsWith("svc.", StringComparison.OrdinalIgnoreCase))
                    .Select(k => k["svc.".Length..])
                    .Where(IsVendorServiceName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var s in localServiceKeys)
                    if (localBackup.Values.TryGetValue("svc."+s, out var m) && !string.IsNullOrWhiteSpace(m))
                        await SetServiceStartModeNativeAsync(s, ScMode(m), token);
                if (localBackup.Values.TryGetValue("task.P508PowerAgent_sdk.enabled", out var enabledBackup) && enabledBackup != null)
                    await SetTaskEnabledAsync(@"\ASUS\P508PowerAgent_sdk", enabledBackup == "1", token);
                else if (localBackup.Values.TryGetValue("task.P508PowerAgent_sdk", out var was) && was=="1")
                    await SetTaskEnabledAsync(@"\ASUS\P508PowerAgent_sdk", true, token);
            }
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        var b = LoadBackup();
        var serviceKeys = b.Values.Keys
            .Where(k => k.StartsWith("svc.", StringComparison.OrdinalIgnoreCase))
            .Select(k => k["svc.".Length..])
            .Where(IsVendorServiceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string[] mismatched = serviceKeys.Where(s =>
            b.Values.TryGetValue("svc."+s, out var expected) && !string.IsNullOrWhiteSpace(expected) &&
            !QueryServiceStartMode(s).Equals(expected, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (mismatched.Length > 0)
            throw new InvalidOperationException("Vendor restore read-back mismatch: " + string.Join(", ", mismatched));
        if (b.Values.TryGetValue("task.P508PowerAgent_sdk.enabled", out var expectedTask) && expectedTask != null)
        {
            bool? actualTask = ReadTaskEnabledState(@"\ASUS\P508PowerAgent_sdk");
            if (!actualTask.HasValue || actualTask.Value != (expectedTask == "1"))
                throw new InvalidOperationException("Vendor restore read-back nepotvrdil původní stav P508PowerAgent tasku.");
        }
    }

    public static async Task<int> OptimizeNetworkAsync(CancellationToken token)
    {
        return await OptimizeNetworkAsyncPhase(token);
    }

    private static uint Ipv4InterfaceIndex(NetworkInterface nic)
    {
        try { return (uint)(nic.GetIPProperties().GetIPv4Properties()?.Index ?? 0); }
        catch { return 0; }
    }

    private static async Task<bool> TrySetActiveMtuAsync(uint interfaceIndex, string name, int mtu, CancellationToken token)
    {
        await RunAsync("netsh.exe", $"interface ipv4 set subinterface \"{name}\" mtu={mtu} store=active", token, true);
        return await ActiveMtuReachedAsync(interfaceIndex, mtu, token);
    }

    private static bool ActiveMtuMatches(uint interfaceIndex, int mtu) =>
        interfaceIndex != 0 && RustNativeCore.TryGetInterfaceMtu(interfaceIndex, 2, out uint readback) && readback == (uint)mtu;

    private static async Task<bool> ActiveMtuReachedAsync(uint interfaceIndex, int mtu, CancellationToken token)
    {
        // Bez indexu není co číst – chovej se jako dosud a nech zápis projít bez ověření.
        if (interfaceIndex == 0 || ActiveMtuMatches(interfaceIndex, mtu)) return true;
        foreach (int delay in new[]{80, 180, 350})
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
            if (ActiveMtuMatches(interfaceIndex, mtu)) return true;
        }
        return false;
    }

    private static async Task<bool> ProbeDfMtuAsync(string host, int mtu, CancellationToken token)
    {
        if (RustNativeCore.IsAvailable && mtu is >= 576 and <= 1500 &&
            System.Net.IPAddress.TryParse(host, out var ip) &&
            ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            uint destination = BitConverter.ToUInt32(ip.GetAddressBytes());
            ushort payload = checked((ushort)(mtu - 28));
            bool native = false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool? verdict = await DfEchoAsync(destination, payload, token);
                if (!verdict.HasValue)
                    break;
                native = true;
                if (verdict.Value)
                    return true;
            }
            if (native)
                return false;
        }
        return await PingDfAsync(host, mtu, token);
    }

    private static async Task<bool?> DfEchoAsync(uint destination, ushort payload, CancellationToken token)
    {
        try
        {
            return await Task.Run(
                () => RustNativeCore.TryIpv4DfEcho(destination, payload, 1200, out bool success) ? success : (bool?)null,
                CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
        }
        catch (TimeoutException) { return null; }
    }
}
