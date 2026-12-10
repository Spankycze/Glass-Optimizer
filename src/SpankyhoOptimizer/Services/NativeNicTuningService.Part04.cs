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

internal static partial class NativeNicTuningService
{
    private static string SetPropertyOnAdapter(string adapterName, string[] names, string value, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        InvalidateAdvancedPropertyCache();
        var prop = FindProperty(ReadAdvancedProperties(adapterName), names)
            ?? throw new PlatformNotSupportedException("Driver nepodporuje: " + string.Join(" / ", names));
        if (prop.DisplayValue.Equals(value, StringComparison.OrdinalIgnoreCase))
            return adapterName + " • " + prop.DisplayName + " = " + prop.DisplayValue;
        if (prop.RegistryValues.Length == 0 || string.IsNullOrWhiteSpace(prop.Path))
            throw new InvalidOperationException("NIC snapshot missing: " + prop.DisplayName);
        bool hadConnectivity = CanReachInternet();
        bool attempted = false;
        return RunNicTransaction(() =>
        {
            token.ThrowIfCancellationRequested();
            attempted = true;
            ApplyAdvancedPropertyWithCmdlet(adapterName, prop.DisplayName, value, token);
            RestartAdapterWithCmdlet(adapterName, token);
            WaitForLink(adapterName, token);
            InvalidateAdvancedPropertyCache();
            var verify = ReadAdvancedProperties(adapterName).FirstOrDefault(x =>
                x.RegistryKeyword.Equals(prop.RegistryKeyword, StringComparison.OrdinalIgnoreCase));
            if (verify == null || !verify.DisplayValue.Equals(value, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Read-back nepotvrdil změnu NIC vlastnosti.");
            if (hadConnectivity && !CanReachInternet())
                throw new InvalidOperationException("Po změně NIC vlastnosti se ztratila konektivita.");
            token.ThrowIfCancellationRequested();
            return adapterName + " • " + prop.DisplayName + " = " + verify.DisplayValue;
        }, () =>
        {
            if (!attempted) return;
            var errors = new List<Exception>();
            try { ApplyRegistryValues(prop.Path, prop.RegistryValues); } catch (Exception ex) { errors.Add(ex); }
            try { RestartAdapterWithCmdlet(adapterName); } catch (Exception ex) { errors.Add(ex); }
            try { VerifyRecoveredConnectivity(adapterName, hadConnectivity); } catch (Exception ex) { errors.Add(ex); }
            try { VerifyRegistrySnapshot(adapterName, prop); } catch (Exception ex) { errors.Add(ex); }
            if (errors.Count > 0) throw new AggregateException("NIC property rollback failed.", errors);
        });
    }

    /// <summary>
    /// Read-only, exact Realtek driver check. A different primary adapter or
    /// unexpected driver values must not be reported as a confirmed drift.
    /// </summary>
    public static string? ReadRealtekGreenEthernetStatus(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindPrimaryAdapterSnapshot();
        token.ThrowIfCancellationRequested();
        if (adapter == null ||
            !string.Equals(adapter.Value.Description,
                "Realtek Gaming 2.5GbE Family Controller", StringComparison.OrdinalIgnoreCase))
            return null;
        string name = adapter.Value.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var advancedProperties = ReadAdvancedProperties(name);
        token.ThrowIfCancellationRequested();
        var matches = advancedProperties.Where(x =>
            string.Equals(x.RegistryKeyword, "EnableGreenEthernet", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1 || matches[0].RegistryValues.Length != 1)
            return null;
        return DecodeGreenEthernetRegistryValue(matches[0].RegistryValues[0]);
    }

    private static bool IsReadbackTarget(string displayName) =>
        RustNativeCore.TryIsNicReadbackTarget(displayName, out bool matched)
            ? matched
            : ReadbackTargets.Contains(displayName, StringComparer.OrdinalIgnoreCase);

    internal static string? DecodeGreenEthernetRegistryValue(string? raw)
    {
        if (RustNativeCore.TryDecodeGreenEthernetValue(raw, out string? decoded))
            return decoded;
        return raw switch
        {
            "0" => "Disabled",
            "1" => "Enabled",
            _ => null
        };
    }

    /// <summary>
    /// Explicit user action only. Writes the Realtek Green Ethernet driver setting
    /// without restarting/disabling the adapter. Never called by periodic monitoring.
    /// A driver may still require its next ordinary initialization to apply the change.
    /// </summary>
    public static string DisableRealtekGreenEthernetNoRestart(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindConnectedPrimaryAdapter()
            ?? throw new InvalidOperationException("Primární aktivní síťový adaptér není dostupný.");
        string name = adapter.Name;
        string description = adapter.Description;
        if (!string.Equals(description, "Realtek Gaming 2.5GbE Family Controller",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Green Ethernet lze tímto tlačítkem změnit pouze na ověřené Realtek Gaming 2.5GbE.");

        // Same one-and-only-one rule the read-only sibling above already applies:
        // SingleOrDefault throws a bare "Sequence contains more than one element"
        // when a driver (or a leftover key from a reinstalled package) exposes the
        // keyword twice, so the ambiguity never reaches the typed answer below.
        var greenEthernet = ReadAdvancedProperties(name)
            .Where(x => string.Equals(x.RegistryKeyword, "EnableGreenEthernet", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (greenEthernet.Length != 1)
            throw new PlatformNotSupportedException(greenEthernet.Length == 0
                ? "Driver neposkytuje vlastnost EnableGreenEthernet."
                : $"Driver poskytuje {greenEthernet.Length} vlastností s klíčem EnableGreenEthernet; nelze určit jednu.");
        var prop = greenEthernet[0];
        if (prop.RegistryValues.SequenceEqual(["0"], StringComparer.Ordinal))
            return "Green Ethernet už je vypnutý. Nebyl proveden žádný zápis.";
        if (!prop.RegistryValues.SequenceEqual(["1"], StringComparer.Ordinal))
            throw new InvalidOperationException("Neznámá původní hodnota driveru. Nic nebylo změněno.");
        string targetDisplay = SelectGreenEthernetDisabledDisplayValue(
            prop.ValidDisplayValues, prop.ValidRegistryValues);
        string operationId = Guid.NewGuid().ToString("N");
        // A failed Prepared record blocks the driver mutation.
        WriteGreenEthernetJournalEntry(operationId, "Prepared", name, description,
            prop.RegistryKeyword, prop.RegistryValues[0]);
        token.ThrowIfCancellationRequested();
        // Resolve the actual driver's localized display value for RegistryValue=0.
        // This operation uses -NoRestart; no adapter reset is requested.
        ApplyAdvancedPropertyWithCmdlet(name, prop.DisplayName, targetDisplay, token);
        InvalidateAdvancedPropertyCache();
        var confirmed = ReadAdvancedProperties(name)
            .Where(x => string.Equals(x.RegistryKeyword, "EnableGreenEthernet", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (confirmed.Length != 1 ||
            !confirmed[0].RegistryValues.SequenceEqual(["0"], StringComparer.Ordinal))
            throw new InvalidOperationException("Ovladač nepotvrdil Green Ethernet=0. Restart adaptéru nebyl proveden.");
        try
        {
            WriteGreenEthernetJournalEntry(operationId, "Applied", name, description,
                prop.RegistryKeyword, prop.RegistryValues[0]);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LogService.Error("default-guard",
                "Green Ethernet=0 was verified but journal Applied receipt could not be saved", ex);
        }
        return name + ": Green Ethernet = Disabled (0); adaptér nebyl restartován.";
    }

    // ValidDisplayValues and ValidRegistryValues are parallel arrays provided
    // by MSFT_NetAdapterAdvancedPropertySettingData. Never assume English text.
    internal static string SelectGreenEthernetDisabledDisplayValue(
        string[] displayValues, string[] registryValues)
    {
        if (RustNativeCore.TrySelectGreenEthernetDisabledIndex(displayValues, registryValues, out int rc))
        {
            if (rc >= 0 && displayValues != null && rc < displayValues.Length)
                return displayValues[rc];
            if (rc == -2)
                throw new InvalidOperationException("Driver neposkytl jednoznačný seznam hodnot Green Ethernet.");
            if (rc == -3)
                throw new InvalidOperationException("Driver poskytl více nejednoznačných vypnutých hodnot.");
            throw new InvalidOperationException("Driver neposkytuje vypnutou hodnotu Green Ethernet=0.");
        }
        if (displayValues == null || registryValues == null ||
            displayValues.Length == 0 || displayValues.Length != registryValues.Length)
            throw new InvalidOperationException("Driver neposkytl jednoznačný seznam hodnot Green Ethernet.");
        int match = -1;
        for (int i = 0; i < registryValues.Length; i++)
        {
            if (!string.Equals(registryValues[i], "0", StringComparison.Ordinal)) continue;
            if (match != -1)
                throw new InvalidOperationException("Driver poskytl více nejednoznačných vypnutých hodnot.");
            match = i;
        }
        if (match < 0 || string.IsNullOrWhiteSpace(displayValues[match]))
            throw new InvalidOperationException("Driver neposkytuje vypnutou hodnotu Green Ethernet=0.");
        return displayValues[match];
    }

    private static void WriteGreenEthernetJournalEntry(string operationId, string phase,
        string adapter, string description, string keyword, string originalRawValue)
    {
        string snapshot = System.Text.Json.JsonSerializer.Serialize(new
        {
            AtUtc = DateTime.UtcNow, OperationId = operationId, Phase = phase,
            GroupId = "green-ethernet", Adapter = adapter,
            Device = description, Keyword = keyword,
            OldRegistryValues = new[] { originalRawValue }, Action = "Set 0 -NoRestart"
        });
        // Share the bounded, crash-conscious append implementation with all
        // other Windows Default Guard writers (periodic + manual UAC).
        WindowsDefaultGuardService.AppendExternalJournalLine(snapshot);
    }

    public static NicPropertyOptionState? ReadPropertyOptions(string[] names, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindConnectedPrimaryAdapter() ?? throw new InvalidOperationException("Nebyl nalezen primární aktivní adaptér.");
        string adapterName = adapter.Name;
        var prop = FindProperty(ReadAdvancedProperties(adapterName), names);
        if (prop == null) return null;
        return new NicPropertyOptionState(
            prop.DisplayName,
            prop.DisplayValue,
            prop.ValidDisplayValues.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public static string SetRscEnabled(bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var adapter = FindConnectedPrimaryAdapter() ?? throw new InvalidOperationException("Nebyl nalezen adaptér aktivní trasy.");
        string adapterName = adapter.Name;
        var before = ReadRscState(adapterName);
        if (before.State != ProviderReadState.Supported)
            throw new PlatformNotSupportedException("RSC není tímto driverem/providerem podporováno: " + FormatRscState(before));
        if (before.Ipv4Enabled == enabled && before.Ipv6Enabled == enabled)
            return $"{adapterName} • RSC = {FormatRscState(before)}";
        bool hadConnectivity = CanReachInternet();
        bool attempted = false;
        return RunNicTransaction(() =>
        {
            token.ThrowIfCancellationRequested();
            attempted = true;
            SetRscEnabledCore(adapterName, enabled, token);
            WaitForLink(adapterName, token);
            var verify = ReadRscState(adapterName);
            if (verify.State != ProviderReadState.Supported || verify.Ipv4Enabled != enabled || verify.Ipv6Enabled != enabled)
                throw new InvalidOperationException("RSC read-back nepotvrdil požadovaný stav.");
            if (hadConnectivity && !CanReachInternet())
                throw new InvalidOperationException("Po změně RSC se ztratila konektivita.");
            token.ThrowIfCancellationRequested();
            return $"{adapterName} • RSC = {FormatRscState(verify)}";
        }, () =>
        {
            if (!attempted) return;
            var errors = new List<Exception>();
            try { SetRscStateCore(adapterName, before.Ipv4Enabled, before.Ipv6Enabled); }
            catch (Exception ex) { errors.Add(ex); }
            try { VerifyRecoveredConnectivity(adapterName, hadConnectivity); }
            catch (Exception ex) { errors.Add(ex); }
            try
            {
                var restored = ReadRscState(adapterName);
                if (restored.State != ProviderReadState.Supported ||
                    restored.Ipv4Enabled != before.Ipv4Enabled || restored.Ipv6Enabled != before.Ipv6Enabled)
                    throw new InvalidOperationException("RSC rollback read-back mismatch.");
            }
            catch (Exception ex) { errors.Add(ex); }
            if (errors.Count > 0) throw new AggregateException("RSC rollback failed.", errors);
        });
    }

    private static void SetRscEnabledCore(string name, bool enabled, CancellationToken token = default) => SetRscStateCore(name, enabled, enabled, token);
}
