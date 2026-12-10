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

    private static async Task ApplyPcHealthAsyncPhase(CancellationToken ct)
    {
        PcHealthOriginal original = await ReadPcHealthOriginalAsync(ct)
            .ConfigureAwait(false);
        PcHealthOriginal actual = ReadPcHealthCurrent();
        if (!PcHealthMatches(original, actual))
        {
            if (!(actual.ValueExisted && actual.Value == 1))
                throw new InvalidOperationException(
                    "PC Health Check se změnil mimo Optimizer; nepřepíšu cizí hodnotu.");

            if (!original.KeyExisted)
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(PcHealthPath, false);
                if (key is null || !CanRemoveOwnedPcHealthKey(
                        false, true, key.GetValueNames().Length,
                        key.GetSubKeyNames().Length != 0, true))
                    throw new InvalidOperationException(
                        "Nový klíč PCHC obsahuje cizí data; automatická úprava je zablokována.");
            }
            return; // Repeated ON, already matches the tweak.
        }

        ct.ThrowIfCancellationRequested();
        using RegistryKey hive = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey keyToWrite = hive.CreateSubKey(PcHealthPath, writable: true)
            ?? throw new IOException("Nelze vytvořit nastavení PCHC.");
        keyToWrite.SetValue(PcHealthValue, 1, RegistryValueKind.DWord);
        ct.ThrowIfCancellationRequested();
        if (keyToWrite.GetValueKind(PcHealthValue) != RegistryValueKind.DWord ||
            keyToWrite.GetValue(PcHealthValue, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int confirmed ||
            confirmed != 1)
            throw new IOException("Windows nepotvrdil PCHC PreviousUninstall DWORD=1.");
    }
}

