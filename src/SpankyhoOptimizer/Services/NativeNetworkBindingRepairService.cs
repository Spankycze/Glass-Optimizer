using System;
using System.Collections.Generic;
using System.Management;
using System.Net.NetworkInformation;
using System.Threading;

namespace SpankyhoOptimizer.Services;

// The WMI provider behind Enable-NetAdapterBinding supports Enable/Disable
// directly. Only an explicit repair action may invoke those mutation methods.
internal static partial class NativeNetworkBindingRepairService
{
    private const string BindingNamespace = @"\\.\root\StandardCimv2";
    // Keep mutation enumeration unfiltered: a provider can change membership
    // while Enable modifies Enabled. Read-only status can use server-side WQL
    // filtering to avoid materializing irrelevant binding objects.
    private const string Query =
        "SELECT Name, ComponentID, Enabled FROM MSFT_NetAdapterBindingSettingData";

    private static HashSet<string> ActiveNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var snapshot = RustNativeCore.TryGetMtuAdapterSnapshot();
        if (snapshot is { Count: > 0 })
        {
            foreach (var adapter in snapshot)
                if (adapter.IsUp && adapter.Name.Length > 0)
                    names.Add(adapter.Name);
            return names;
        }
        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            if (adapter.OperationalStatus == OperationalStatus.Up)
                names.Add(adapter.Name);
        return names;
    }

    internal static bool RequiresRepair(string name, string component, bool enabled,
        ISet<string> activeNames) =>
        !enabled && activeNames.Contains(name) &&
        (component.Equals("ms_tcpip6", StringComparison.OrdinalIgnoreCase) ||
         component.Equals("ms_pacer", StringComparison.OrdinalIgnoreCase));

    internal static IReadOnlyList<string> ReadDisabled(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var active = ActiveNames();
        IReadOnlyList<(string Name, string ComponentId)>? rows = RustNativeCore.TryGetDisabledBindings();
        if (rows is null)
            throw new InvalidOperationException("NativeCore nevrátil vypnuté vazby adaptérů.");
        var disabled = new List<string>(rows.Count);
        foreach ((string name, string component) in rows)
        {
            token.ThrowIfCancellationRequested();
            // The native query already restricts the rows to disabled bindings
            // of the two components; only the active-adapter filter is left.
            if (RequiresRepair(name, component, false, active))
                disabled.Add("Binding " + name + ":" + component);
        }
        return disabled;
    }

    internal static int EnableDisabled(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var active = ActiveNames();
        var changed = new List<(string Path, string Name, string Component)>();
        return EnableDisabledPhase(token, active, changed);
    }

    private static void InvokeChecked(ManagementObject binding, string method)
    {
        using var result = binding.InvokeMethod(method, null, null);
        if (result == null || Convert.ToUInt32(result["ReturnValue"] ?? uint.MaxValue) != 0)
            throw new InvalidOperationException("Network binding " + method +
                " failed: " + binding["Name"] + ":" + binding["ComponentID"] +
                " return=" + (result?["ReturnValue"]?.ToString() ?? "missing"));
    }

    internal static void VerifyReadOnly()
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Ethernet" };
        if (!RequiresRepair("Ethernet", "ms_tcpip6", false, active) ||
            !RequiresRepair("ethernet", "MS_PACER", false, active) ||
            RequiresRepair("Ethernet", "ms_tcpip6", true, active) ||
            RequiresRepair("Wifi", "ms_pacer", false, active) ||
            RequiresRepair("Ethernet", "ms_tcpip", false, active))
            throw new InvalidOperationException("Native network binding selection regression.");
        using var klass = new ManagementClass(BindingNamespace,
            "MSFT_NetAdapterBindingSettingData", null);
        klass.Get();
        if (klass.Methods["Enable"] == null || klass.Methods["Disable"] == null)
            throw new InvalidOperationException("Network binding native methods missing.");
        // No mutations: the read-only rows must come from the native query and
        // stay inside the two components the repair is allowed to touch.
        IReadOnlyList<(string Name, string ComponentId)> rows =
            RustNativeCore.TryGetDisabledBindings()
                ?? throw new InvalidOperationException("NativeCore nevrátil vypnuté vazby adaptérů.");
        foreach ((string name, string component) in rows)
            if (string.IsNullOrWhiteSpace(name) ||
                (!component.Equals("ms_tcpip6", StringComparison.OrdinalIgnoreCase) &&
                 !component.Equals("ms_pacer", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException(
                    "Native network binding rows are outside the repaired components.");
    }
}