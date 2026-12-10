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
    private static string RunNicTransaction(Func<string> apply, Action restore)
    {
        try { return apply(); }
        catch (Exception original)
        {
            try { restore(); }
            catch (Exception recovery)
            {
                LogService.Error("nic", "NIC rollback incomplete", recovery);
                throw new AggregateException("NIC změna selhala a obnovení původního stavu nebylo potvrzeno.",
                    original, recovery);
            }
            throw;
        }
    }

    private static void VerifyRegistrySnapshot(string name, NicProperty before)
    {
        InvalidateAdvancedPropertyCache();
        var actual = ReadAdvancedProperties(name).FirstOrDefault(x =>
            x.RegistryKeyword.Equals(before.RegistryKeyword, StringComparison.OrdinalIgnoreCase));
        if (actual == null || !actual.RegistryValues.SequenceEqual(before.RegistryValues, StringComparer.Ordinal))
            throw new InvalidOperationException("NIC rollback read-back mismatch: " + before.DisplayName);
    }

    private static void VerifyRecoveredConnectivity(string name, bool hadConnectivity)
    {
        WaitForLink(name, CancellationToken.None);
        if (hadConnectivity && !CanReachInternet())
            throw new InvalidOperationException("NIC rollback neobnovil původní konektivitu.");
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetBestInterface(uint destination, out uint interfaceIndex);

    internal static string FindPrimaryAdapterNameFast()
    {
        // The same destination as the connectivity check; this only reads Windows' routing table.
        if (GetBestInterface(0x01010101, out uint index) != 0) return string.Empty;
        // Resolve the route-selected index through the existing NativeCore
        // snapshot instead of walking managed NetworkInterface/IP properties.
        var adapters = RustNativeCore.TryGetMtuAdapterSnapshot();
        if (adapters is null) return string.Empty;
        return adapters.FirstOrDefault(x =>
            x.IsUp && x.Ipv4Index == index && x.Type != (uint)NetworkInterfaceType.Loopback).Name;
    }

    /// The route-selected adapter, but only while its link is up, which is what
    /// the previous `MediaConnectState=1` CIM filter guaranteed before a write.
    /// A refused or missing native answer counts as not connected, so a
    /// mutating caller never runs against an adapter it cannot see.
    private static (string Name, string Description)? FindConnectedPrimaryAdapter()
    {
        string name = FindPrimaryAdapterNameFast();
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (RustNativeCore.TryGetNicMediaConnectState(name) != 1) return null;
        var adapters = RustNativeCore.TryGetMtuAdapterSnapshot();
        if (adapters is null) return null;
        var adapter = adapters.FirstOrDefault(x =>
            string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return (name, adapter.Description ?? string.Empty);
    }

    private static (string Name, string Description, ulong Speed)? FindPrimaryAdapterSnapshot()
    {
        string name = FindPrimaryAdapterNameFast();
        if (string.IsNullOrWhiteSpace(name)) return null;
        var adapters = RustNativeCore.TryGetMtuAdapterSnapshot();
        if (adapters is null) return null;
        var adapter = adapters.FirstOrDefault(x =>
            x.IsUp && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(adapter.Name)
            ? null
            : (adapter.Name, adapter.Description, adapter.Speed);
    }

    private static (int MediaConnectState, int Rss, int RscIpv4, int RscIpv6, int SelectiveSuspend)? _linkCache;

    internal static (int MediaConnectState, int Rss, int RscIpv4, int RscIpv6, int SelectiveSuspend)?
        ReadNicLinkSettings(string name)
    {
        lock (LinkCacheLock)
        {
            if (_linkCache != null &&
                string.Equals(_linkCacheAdapter, name, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _linkCacheAt <= LinkCacheTtl)
                return _linkCache;
            var row = RustNativeCore.TryGetNicLinkSettings(name);
            if (row is null) return null;
            bool rejected = row.Value.MediaConnectState == LinkQueryRejected ||
                row.Value.Rss == LinkQueryRejected || row.Value.RscIpv4 == LinkQueryRejected ||
                row.Value.RscIpv6 == LinkQueryRejected || row.Value.SelectiveSuspend == LinkQueryRejected;
            if (rejected) return row;
            _linkCache = row;
            _linkCacheAdapter = name;
            _linkCacheAt = DateTime.UtcNow;
            return _linkCache;
        }
    }

    internal static void InvalidateAdvancedPropertyCache()
    {
        lock (AdvancedPropertyCacheLock)
        {
            _advancedPropertyCacheGeneration++;
            _advancedPropertyCache = null;
            _advancedPropertyCacheAdapter = string.Empty;
            _advancedPropertyCacheAt = default;
        }
        lock (CapabilityCacheLock)
        {
            _capabilityCacheGeneration++;
            _capabilityCache = null;
            _capabilityCacheAdapter = string.Empty;
            _capabilityCacheAt = default;
        }
        lock (LinkCacheLock)
        {
            _linkCache = null;
            _linkCacheAdapter = string.Empty;
            _linkCacheAt = default;
        }
    }

    private static List<NicProperty> ReadAdvancedProperties(string name)
    {
        int generation;
        lock (AdvancedPropertyCacheLock)
        {
            generation = _advancedPropertyCacheGeneration;
            if (_advancedPropertyCache != null &&
                string.Equals(_advancedPropertyCacheAdapter, name, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _advancedPropertyCacheAt <= AdvancedPropertyCacheTtl)
                return _advancedPropertyCache;
        }

        string? text = RustNativeCore.TryGetNicAdvancedProperties(name);
        if (text is null)
            throw new InvalidOperationException("NativeCore nevrátil pokročilé vlastnosti adaptéru.");
        var list = ParseAdvancedProperties(text);

        lock (AdvancedPropertyCacheLock)
        {
            if (generation != _advancedPropertyCacheGeneration)
                throw new InvalidOperationException("Stav síťové karty se během načítání změnil; opakujte načtení.");
            _advancedPropertyCache = list;
            _advancedPropertyCacheAdapter = name;
            _advancedPropertyCacheAt = DateTime.UtcNow;
        }
        return list;
    }

    // Rows PATH, DISPLAY_NAME, DISPLAY_VALUE, REGISTRY_KEYWORD and the three
    // value lists, whose items NativeCore separates with U+001F. An empty list
    // cell stays an empty array, exactly as the managed reader produced it.
    private static List<NicProperty> ParseAdvancedProperties(string text)
    {
        var list = new List<NicProperty>(32);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 7 || string.IsNullOrWhiteSpace(fields[0]))
                throw new InvalidOperationException("NativeCore vrátil neúplnou řádku pokročilých vlastností.");
            list.Add(new NicProperty(fields[1], fields[2], fields[3], fields[0],
                SplitCellList(fields[4]), SplitCellList(fields[5]), SplitCellList(fields[6])));
        }
        return list;
    }

    private static string[] SplitCellList(string cell) =>
        cell.Length == 0 ? Array.Empty<string>() : cell.Split('\u001F');

    private static List<NicProperty> FindProperties(List<NicProperty> properties, string[] names)
    {
        List<NicProperty>? matches = null;
        for (int i = 0; i < properties.Count; i++)
        {
            var prop = properties[i];
            for (int n = 0; n < names.Length; n++)
            {
                string name = names[n];
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!PropertyTokenEquals(prop.DisplayName, name) &&
                    !PropertyTokenEquals(prop.RegistryKeyword, name))
                    continue;

                (matches ??= new List<NicProperty>()).Add(prop);
                break;
            }
        }
        if (matches == null) return new List<NicProperty>(0);
        return matches;
    }

    private static NicProperty? FindProperty(List<NicProperty> properties, string[] names)
    {
        for (int i = 0; i < properties.Count; i++)
        {
            var prop = properties[i];
            for (int n = 0; n < names.Length; n++)
            {
                string name = names[n];
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (PropertyTokenEquals(prop.DisplayName, name) ||
                    PropertyTokenEquals(prop.RegistryKeyword, name))
                    return prop;
            }
        }
        return null;
    }

    private static bool PropertyTokenEquals(string left, string right)
    {
        int li = 0;
        int ri = 0;
        while (true)
        {
            while (li < left.Length && !char.IsLetterOrDigit(left[li])) li++;
            while (ri < right.Length && !char.IsLetterOrDigit(right[ri])) ri++;

            bool leftDone = li >= left.Length;
            bool rightDone = ri >= right.Length;
            if (leftDone || rightDone)
                return leftDone && rightDone;

            if (char.ToLowerInvariant(left[li]) != char.ToLowerInvariant(right[ri]))
                return false;
            li++;
            ri++;
        }
    }

    private static string ResolveRegistryValue(NicProperty prop, string displayValue)
    {
        for (int i = 0; i < prop.ValidDisplayValues.Length; i++)
            if (prop.ValidDisplayValues[i].Equals(displayValue, StringComparison.OrdinalIgnoreCase) && i < prop.ValidRegistryValues.Length)
                return prop.ValidRegistryValues[i];
        if (prop.ValidRegistryValues.Contains(displayValue, StringComparer.OrdinalIgnoreCase)) return displayValue;
        throw new InvalidOperationException($"Driver nenabízí hodnotu {displayValue} pro {prop.DisplayName}.");
    }
}
