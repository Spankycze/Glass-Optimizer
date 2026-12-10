using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    private const string StoreUpdatesId = "gt.sys.storeautoupdate";
    private const string StoreUpdatesBackupId = "gt.sys.storeautoupdate.original-v1";
    private const string StoreUpdatesKey = @"SOFTWARE\Policies\Microsoft\WindowsStore";
    private const string StoreUpdatesValue = "AutoDownload";
    private const string StoreUpdatesReceiptVersion = "store-autoupdate-original-v1";
    private static readonly SemaphoreSlim StoreUpdatesGate = new(1, 1);
    private static string StoreUpdatesReceiptPath =>
        Path.Combine(LogService.Root, "store-autoupdate-original-v1.txt");

    internal readonly record struct StoreUpdateOriginal(
        bool KeyExisted, bool ValueExisted, int Value);

    internal static string EncodeStoreUpdateOriginal(StoreUpdateOriginal original) =>
        StoreUpdatesReceiptVersion + "|" + StoreUpdatesId + "|" +
        (original.KeyExisted ? "1" : "0") + "|" +
        (original.ValueExisted ? "1" : "0") + "|" +
        (original.ValueExisted ? original.Value.ToString(
            System.Globalization.CultureInfo.InvariantCulture) : "-");

    internal static StoreUpdateOriginal DecodeStoreUpdateOriginal(string receipt)
    {
        string[] fields = receipt.TrimEnd('\r', '\n').Split('|');
        if (fields.Length != 5 || fields[0] != StoreUpdatesReceiptVersion ||
            fields[1] != StoreUpdatesId ||
            fields[2] is not ("0" or "1") || fields[3] is not ("0" or "1") ||
            (fields[2] == "0" && fields[3] == "1") ||
            (fields[3] == "0" && fields[4] != "-") ||
            (fields[3] == "1" && !int.TryParse(
                fields[4], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out _)))
            throw new InvalidDataException(
                "Záznam původní politiky Microsoft Store je poškozený.");

        return new StoreUpdateOriginal(fields[2] == "1", fields[3] == "1",
            fields[3] == "1"
                ? int.Parse(fields[4], System.Globalization.CultureInfo.InvariantCulture)
                : 0);
    }

    internal static bool IsStoreUpdatePolicyDisabled(
        bool valueExisted, RegistryValueKind kind, object? value) =>
        valueExisted && kind == RegistryValueKind.DWord &&
        value is int number && number == 2;

    private static StoreUpdateOriginal InspectStoreOriginal()
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = root.OpenSubKey(StoreUpdatesKey, writable: false);
        if (key is null) return new StoreUpdateOriginal(false, false, 0);
        // The open handle is kept only to tell an absent key from an absent value.
        // One native point read then answers presence, type and data together,
        // where the managed path enumerated every value name of the key first.
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            RegistryHive.LocalMachine, RegistryView.Registry64,
            StoreUpdatesKey, StoreUpdatesValue);
        if (reading is { } answer)
        {
            if (!answer.Present) return new StoreUpdateOriginal(true, false, 0);
            if (answer.Kind != (int)RegistryValueKind.DWord ||
                answer.Value is not int nativeExisting)
                throw new InvalidOperationException(
                    "Microsoft Store používá jiný datový typ zásady; cizí nastavení se nepřepisuje.");
            return new StoreUpdateOriginal(true, true, nativeExisting);
        }
        if (!key.GetValueNames().Contains(StoreUpdatesValue,
                StringComparer.OrdinalIgnoreCase))
            return new StoreUpdateOriginal(true, false, 0);
        if (key.GetValueKind(StoreUpdatesValue) != RegistryValueKind.DWord ||
            key.GetValue(StoreUpdatesValue, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int existing)
            throw new InvalidOperationException(
                "Microsoft Store používá jiný datový typ zásady; cizí nastavení se nepřepisuje.");
        return new StoreUpdateOriginal(true, true, existing);
    }


    private static Task<bool> DetectStoreUpdatesDisabledAsync(CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? key = root.OpenSubKey(StoreUpdatesKey, writable: false);
            if (key is null) return false;
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.LocalMachine, RegistryView.Registry64,
                StoreUpdatesKey, StoreUpdatesValue);
            if (reading is { } answer)
                return IsStoreUpdatePolicyDisabled(
                    answer.Present,
                    answer.Present ? (RegistryValueKind)answer.Kind : RegistryValueKind.None,
                    answer.Value);
            // Older native core: the managed reader enumerates the value names.
            bool exists = key.GetValueNames().Contains(StoreUpdatesValue,
                StringComparer.OrdinalIgnoreCase);
            return IsStoreUpdatePolicyDisabled(
                exists,
                exists ? key.GetValueKind(StoreUpdatesValue) : RegistryValueKind.None,
                key.GetValue(StoreUpdatesValue, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames));
        }, ct);


    private static Task RemoveStoreUpdatesOwnedKeyAsync(CancellationToken ct) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using RegistryKey hive = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? parent = hive.OpenSubKey(
                @"SOFTWARE\Policies\Microsoft", writable: true);
            if (parent is null) return;
            using (RegistryKey? key = parent.OpenSubKey("WindowsStore", writable: false))
            {
                if (key is null) return;
                // One enumeration carries both the count and the owned value name.
                string[] names = key.GetValueNames();
                if (!CanDeleteOwnedStorePolicyKey(
                        false, true, names.Length,
                        key.GetSubKeyNames().Length != 0,
                        names.Contains(StoreUpdatesValue,
                            StringComparer.OrdinalIgnoreCase) &&
                        key.GetValueKind(StoreUpdatesValue) == RegistryValueKind.DWord &&
                        key.GetValue(StoreUpdatesValue) is int value && value == 2))
                    throw new InvalidOperationException(
                        "Klíč Microsoft Store obsahuje cizí úpravy; nebude odstraněn.");
            }
            ct.ThrowIfCancellationRequested();
            // Nonrecursive: never delete a late-added child subtree.
            parent.DeleteSubKey("WindowsStore", throwOnMissingSubKey: false);
            using RegistryKey? after = parent.OpenSubKey("WindowsStore", writable: false);
            if (after is not null)
                throw new IOException("Windows nepotvrdil obnovení nepřítomné politiky Store.");
        }, ct);


}
