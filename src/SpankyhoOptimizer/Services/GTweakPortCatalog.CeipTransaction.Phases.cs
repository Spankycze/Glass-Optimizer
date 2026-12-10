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

    private static async Task ApplyCeipOffAsyncPhase(CancellationToken token)
    {
        CeipOriginal original = await ReadCeipOriginalAsync(token).ConfigureAwait(false);
        CeipOriginal current = InspectCeipCurrent();
        if (!CeipStatesMatch(original, current))
        {
            if (!current.ValueExisted || current.Value != 0)
                throw new InvalidOperationException(
                    "CEIP změnil jiný program; jeho hodnotu nebudu přepisovat.");
            if (!original.KeyExisted)
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(CeipRegistryPath, false);
                if (key is null ||
                    !CanRemoveOwnedCeipKey(false, true, key.GetValueNames().Length,
                        key.GetSubKeyNames().Length != 0, true))
                    throw new InvalidOperationException(
                        "CEIP klíč obsahuje další nastavení; nelze ho převzít.");
            }
            return; // Already applied by this tweak; do not overwrite its backup.
        }

        token.ThrowIfCancellationRequested();
        using RegistryKey hive = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey target = hive.CreateSubKey(CeipRegistryPath, writable: true)
            ?? throw new IOException("CEIP policy nelze otevřít k zápisu.");
        target.SetValue(CeipValueName, 0, RegistryValueKind.DWord);
        token.ThrowIfCancellationRequested();
        if (target.GetValueKind(CeipValueName) != RegistryValueKind.DWord ||
            target.GetValue(CeipValueName, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int value || value != 0)
            throw new IOException("Windows nepotvrdil CEIPEnable REG_DWORD 0.");
    }
}

