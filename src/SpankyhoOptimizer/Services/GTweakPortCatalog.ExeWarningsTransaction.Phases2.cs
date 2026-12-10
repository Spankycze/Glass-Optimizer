using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task ApplyExeWarningsDisabledAsyncPhase(CancellationToken ct)
    {
        var receipt = await ReadExeWarningsReceiptAsync(ct).ConfigureAwait(false);
        bool[] originallyExisted = [receipt.LmExisted, receipt.CuExisted];
        RegistryHive[] hives = [RegistryHive.LocalMachine, RegistryHive.CurrentUser];
        string[] paths = [ExeWarningsLmPath, ExeWarningsCuPath];
        string[] names = [ExeWarningsLmName, ExeWarningsCuName];
        int[] desired = [1, 0];

        for (int i = 0; i < hives.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(hives[i], RegistryView.Registry64);
            if (!originallyExisted[i])
            {
                using RegistryKey? current = root.OpenSubKey(paths[i], false);
                string[] existingValues = current?.GetValueNames() ?? [];
                if (current is not null &&
                    !CanDeleteExeWarningsCreatedKey(false, true,
                        existingValues.Length,
                        current.GetSubKeyNames().Length != 0,
                        HasExpectedExeWarningValue(current, existingValues,
                            names[i], desired[i])))
                    throw new InvalidOperationException(
                        "Cizí registry změny EXE varování nesmějí být přepsány.");
            }
            using RegistryKey key = root.CreateSubKey(paths[i], writable: true)
                ?? throw new IOException("Nastavení EXE varování nelze otevřít.");
            key.SetValue(names[i], desired[i], RegistryValueKind.DWord);
            ct.ThrowIfCancellationRequested();
            if (!HasExpectedExeWarningValue(key, key.GetValueNames(),
                    names[i], desired[i]))
                throw new IOException("Windows nepotvrdil hodnotu: " + names[i]);
        }
    }
}

