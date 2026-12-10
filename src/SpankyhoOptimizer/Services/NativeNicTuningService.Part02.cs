using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{
    private static void SetRscStateCore(string name, bool ipv4, bool ipv6, CancellationToken token = default)
    {
        RunNicMutationCommand("$ErrorActionPreference='Stop'; Set-NetAdapterRsc -Name " + PsLiteralPattern(name) +
            " -IPv4Enabled $" + ipv4.ToString().ToLowerInvariant() +
            " -IPv6Enabled $" + ipv6.ToString().ToLowerInvariant() + " -ErrorAction Stop", 20000, token);
        InvalidateAdvancedPropertyCache();
    }


    public static string ApplyPerformanceProfile(CancellationToken token)
    {
        var (adapterName, rssBefore, selectiveBefore, log, planned, attempted, changeRss, changeSelective, hadConnectivity) = PlanPerformanceProfilePhase(token);
        return ApplyPerformanceTransactionPhase(token, adapterName, rssBefore, selectiveBefore, log, planned, attempted, changeRss, changeSelective, hadConnectivity);
    }


    private enum ProviderReadState
    {
        Supported,
        Unsupported,
        Error
    }

    private sealed record RssReadResult(ProviderReadState State, bool Enabled, string? ErrorMessage = null);
    private sealed record RscReadResult(ProviderReadState State, bool Ipv4Enabled, bool Ipv6Enabled, string? ErrorMessage = null);
    private sealed record SelectiveSuspendReadResult(ProviderReadState State, string Value, string? ErrorMessage = null);

    private sealed record NicProperty(string DisplayName, string DisplayValue, string RegistryKeyword, string Path,
        string[] RegistryValues, string[] ValidDisplayValues, string[] ValidRegistryValues);

    private static readonly object AdvancedPropertyCacheLock = new();
    private static readonly TimeSpan AdvancedPropertyCacheTtl = TimeSpan.FromSeconds(8);
    private static string _advancedPropertyCacheAdapter = string.Empty;
    private static DateTime _advancedPropertyCacheAt;
    private static List<NicProperty>? _advancedPropertyCache;
    private static int _advancedPropertyCacheGeneration;

    private static readonly object CapabilityCacheLock = new();
    private static string _capabilityCacheAdapter = string.Empty;
    private static DateTime _capabilityCacheAt;
    private static IReadOnlyDictionary<string, string>? _capabilityCache;
    private static int _capabilityCacheGeneration;

    // Link settings come from one NativeCore row, so the three readers that ask
    // for RSS, RSC and Selective Suspend share it instead of each paying for the
    // whole row. A rejected query is never cached, unlike the other snapshots.
    private static readonly object LinkCacheLock = new();
    private static readonly TimeSpan LinkCacheTtl = TimeSpan.FromSeconds(2);
    private static string _linkCacheAdapter = string.Empty;
    private static DateTime _linkCacheAt;

    internal const int LinkQueryRejected = -3;
    internal const int LinkNoRow = -2;
    internal const int LinkMissingProperty = -1;


}
