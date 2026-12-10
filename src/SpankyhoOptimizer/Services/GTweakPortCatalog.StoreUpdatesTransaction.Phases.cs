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

    private static void RemoveStoreUpdatesOwnedKeyPhase(CancellationToken ct)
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
    }
}

