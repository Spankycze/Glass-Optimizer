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

    private static async Task ApplyStoreUpdatesDisabledAsyncPhase(CancellationToken ct)
    {
        StoreUpdateOriginal original = await ReadStoreOriginalAsync(ct).ConfigureAwait(false);
        StoreUpdateOriginal current = InspectStoreOriginal();

        if (StoreOriginalMatches(original, current))
        {
            // Original path can be entirely absent, in which case the policy
            // subtree is created only after a successful durable backup.
        }
        else if (current.ValueExisted && current.Value == 2)
        {
            // Already ours from a previous ON. Protect a newly created
            // originally-absent policy subtree with foreign registry content.
            if (!original.KeyExisted)
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(StoreUpdatesKey, false);
                if (key is null ||
                    !CanDeleteOwnedStorePolicyKey(false, true,
                        key.GetValueNames().Length,
                        key.GetSubKeyNames().Length != 0, true))
                    throw new InvalidOperationException(
                        "Zásada Store obsahuje cizí změny; nemohu ji bezpečně převzít.");
            }
            return;
        }
        else
            throw new InvalidOperationException(
                "Zásada Store se změnila mimo Optimizer; její hodnotu nepřepíšu.");

        ct.ThrowIfCancellationRequested();
        using RegistryKey hive = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey keyToWrite = hive.CreateSubKey(StoreUpdatesKey, writable: true)
            ?? throw new IOException("Nelze otevřít zásady Microsoft Store.");
        keyToWrite.SetValue(StoreUpdatesValue, 2, RegistryValueKind.DWord);
        ct.ThrowIfCancellationRequested();
        if (keyToWrite.GetValueKind(StoreUpdatesValue) != RegistryValueKind.DWord ||
            keyToWrite.GetValue(StoreUpdatesValue, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int value || value != 2)
            throw new IOException("Windows nepotvrdil Store AutoDownload DWORD=2.");
    }
}

