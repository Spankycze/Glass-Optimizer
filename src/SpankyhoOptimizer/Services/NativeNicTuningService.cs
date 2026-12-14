using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record NicPropertyOptionState(
    string DisplayName,
    string CurrentValue,
    IReadOnlyList<string> ValidValues);

internal static partial class NativeNicTuningService
{
    private static readonly object ReadScopeLock = new();
    private static ManagementScope? _readScope;

    private static ManagementScope GetReadScope()
    {
        lock (ReadScopeLock)
        {
            if (_readScope == null || !_readScope.IsConnected)
            {
                _readScope = new ManagementScope(@"\\.\root\StandardCimv2");
                _readScope.Connect();
            }
            return _readScope;
        }
    }

    internal static void PrewarmReadScope()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _ = GetReadScope();
        long scopeMs = sw.ElapsedMilliseconds;

        string name = FindPrimaryAdapterNameFast();
        if (!string.IsNullOrWhiteSpace(name))
            _ = ReadCapabilities(CancellationToken.None);

        LogService.Info("performance",
            $"NIC_PROVIDER_PREWARM scopeMs={scopeMs} capabilityMs={sw.ElapsedMilliseconds - scopeMs} totalMs={sw.ElapsedMilliseconds}");
    }

    private static bool CanReachInternet()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            IAsyncResult connect = socket.BeginConnect("1.1.1.1", 443, null, null);
            if (!connect.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(2), exitContext: false))
                return false;
            socket.EndConnect(connect);
            return socket.Connected;
        }
        catch { return false; }
    }

    private static readonly string[] ReadbackTargets =
    {
        "Energy-Efficient Ethernet", "Energy Efficient Ethernet", "EEE", "Advanced EEE",
        "Green Ethernet", "Green Ethernet Lite", "Power Saving Mode", "System Idle Power Saver",
        "Ultra Low Power Mode", "Gigabit Lite", "Auto Disable Gigabit", "Receive Side Scaling",
        "RSS", "Reduce Speed On Power Down", "Interrupt Moderation", "Flow Control",
        "Packet Coalescing", "Large Send Offload v2 (IPv4)", "Large Send Offload v2 (IPv6)",
        "Receive Buffers", "Transmit Buffers"
    };
    private static readonly string[] ReceiveBufferNames = { "Receive Buffers", "ReceiveBuffers", "*ReceiveBuffers" };
    private static readonly string[] TransmitBufferNames = { "Transmit Buffers", "TransmitBuffers", "*TransmitBuffers" };
    private static readonly string[] InterruptModerationNames = { "Interrupt Moderation", "InterruptModeration" };
    private static readonly string[] FlowControlNames = { "Flow Control", "FlowControl" };
    private static readonly string[] PacketCoalescingNames = { "Packet Coalescing", "DMA Coalescing", "PacketCoalescing", "DMACoalescing" };
    private static readonly string[] EeeNames = { "Energy-Efficient Ethernet", "Energy Efficient Ethernet", "EEE", "Advanced EEE" };
    private static readonly string[] GreenEthernetNames = { "Green Ethernet", "Green Ethernet Lite", "EnableGreenEthernet" };
    private static readonly string[] PowerSavingNames = { "Power Saving Mode", "System Idle Power Saver", "Ultra Low Power Mode", "PowerSavingMode" };
    private static readonly string[] LsoIpv4Names = { "Large Send Offload v2 (IPv4)", "Large Send Offload V2 (IPv4)", "*LsoV2IPv4" };
    private static readonly string[] LsoIpv6Names = { "Large Send Offload v2 (IPv6)", "Large Send Offload V2 (IPv6)", "*LsoV2IPv6" };

    public static string ReadSummary(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindPrimaryAdapterSnapshot()
            ?? throw new InvalidOperationException("NativeCore nevrátil aktivní síťový adaptér.");
        string name = adapter.Name;
        var sb = new StringBuilder();
        sb.AppendLine(name + " — " + adapter.Description);
        foreach (var prop in ReadAdvancedProperties(name))
            if (IsReadbackTarget(prop.DisplayName))
                sb.AppendLine(prop.DisplayName + " = " + prop.DisplayValue);
        var rss = ReadRssState(name);
        sb.AppendLine("RSS = " + FormatRssState(rss));
        var rsc = ReadRscState(name);
        sb.AppendLine("RSC = " + FormatRscState(rsc));
        var selective = ReadSelectiveSuspend(name);
        sb.AppendLine("Selective Suspend = " + FormatSelectiveSuspendState(selective));
        return sb.ToString().TrimEnd();
    }

    public static string ReadDetailedSummary(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindPrimaryAdapterSnapshot()
            ?? throw new InvalidOperationException("NativeCore nevrátil aktivní síťový adaptér.");
        string name = adapter.Name;
        var sb = new StringBuilder();
        sb.AppendLine("Adapter: " + name);
        sb.AppendLine("Description: " + adapter.Description);
        sb.AppendLine("Link: " + FormatLink((long)Math.Min(adapter.Speed, (ulong)long.MaxValue)));
        sb.AppendLine("Driver: NativeCore snapshot");
        sb.AppendLine();
        sb.AppendLine("Advanced properties:");
        foreach (var prop in ReadAdvancedProperties(name))
            if (IsReadbackTarget(prop.DisplayName))
                sb.AppendLine(prop.DisplayName + " = " + prop.DisplayValue);
        var rss = ReadRssState(name);
        sb.AppendLine("RSS = " + FormatRssState(rss));
        var rsc = ReadRscState(name);
        sb.AppendLine("RSC = " + FormatRscState(rsc));
        var selective = ReadSelectiveSuspend(name);
        sb.AppendLine("Selective Suspend = " + FormatSelectiveSuspendState(selective));
        return sb.ToString().TrimEnd();
    }

    public static string SetPropertyEnabled(string[] names, bool enabled, CancellationToken token)
        => SetPropertyEnabled(names, enabled, null, token);

    public static string SetPropertyEnabled(string[] names, bool enabled, string? expectedAdapterName, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindConnectedPrimaryAdapter() ?? throw new InvalidOperationException("Nebyl nalezen primární aktivní adaptér.");
        string adapterName = adapter.Name;
        EnsureExpectedAdapter(adapterName, expectedAdapterName);
        InvalidateAdvancedPropertyCache();
        var prop = FindProperty(ReadAdvancedProperties(adapterName), names);
        if (prop == null)
            throw new PlatformNotSupportedException($"Aktivní NIC driver vlastnost '{string.Join(" / ", names)}' nepodporuje.");

        if (!RustNativeCore.TrySelectNicToggleTarget(prop.ValidDisplayValues, enabled, out string? target))
        {
            target = enabled
                ? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Rx & Tx Enabled", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Enabled", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("On", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Yes", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Rx Enabled", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Tx Enabled", StringComparison.OrdinalIgnoreCase))
                : prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("Off", StringComparison.OrdinalIgnoreCase))
                    ?? prop.ValidDisplayValues.FirstOrDefault(x => x.Equals("No", StringComparison.OrdinalIgnoreCase));
        }

        if (string.IsNullOrWhiteSpace(target))
            throw new InvalidOperationException($"Driver nenabízí {(enabled ? "zapnutou" : "vypnutou")} hodnotu pro {prop.DisplayName}.");

        // Do not resolve the active route again after reading this driver's values.
        return SetPropertyOnAdapter(adapterName, names, target, token);
    }

    private static void EnsureExpectedAdapter(string actual, string? expected)
    {
        if (expected != null && (string.IsNullOrWhiteSpace(expected) ||
            !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Aktivní síťový adaptér se změnil; obnovte stránku Síť. Jiný adaptér nebyl změněn.");
    }

    public static string SetProperty(string[] names, string value, CancellationToken token)
        => SetProperty(names, value, null, token);

    public static string SetProperty(string[] names, string value, string? expectedAdapterName, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindConnectedPrimaryAdapter() ?? throw new InvalidOperationException("Nebyl nalezen adaptér aktivní trasy.");
        EnsureExpectedAdapter(adapter.Name, expectedAdapterName);
        return SetPropertyOnAdapter(adapter.Name, names, value, token);
    }


}
