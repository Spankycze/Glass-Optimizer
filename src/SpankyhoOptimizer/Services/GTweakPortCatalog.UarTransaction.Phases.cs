using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task ApplyUarDisabledAsyncPhase(CancellationToken ct)
    {
        UarOriginal baseline = await ReadUarOriginalAsync(ct).ConfigureAwait(false);
        UarOriginal current = InspectUarState();
        if (!UarMatches(baseline, current))
        {
            if (!current.ValueExisted || current.Value != 1)
                throw new InvalidOperationException(
                    "DisableUAR byl změněn jiným nástrojem; cizí hodnotu nepřepíšu.");
            if (!baseline.KeyExisted)
            {
                using RegistryKey hive = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = hive.OpenSubKey(UarRegistryPath, false);
                if (!HasOnlyUarOwnedValue(key))
                    throw new InvalidOperationException(
                        "Nový AppCompat klíč obsahuje další data; nelze ho převzít.");
            }
            return; // Subsequent ON does not replace the original receipt.
        }

        ct.ThrowIfCancellationRequested();
        using RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey target = root.CreateSubKey(UarRegistryPath, writable: true)
            ?? throw new IOException("Není možné otevřít AppCompat policy.");
        target.SetValue(UarRegistryName, 1, RegistryValueKind.DWord);
        ct.ThrowIfCancellationRequested();
        if (target.GetValueKind(UarRegistryName) != RegistryValueKind.DWord ||
            target.GetValue(UarRegistryName, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int v || v != 1)
            throw new IOException("Windows nepotvrdil DisableUAR REG_DWORD 1.");
    }
}

