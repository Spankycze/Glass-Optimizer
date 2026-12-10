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

    private static void RemoveOwnedCeipKeyPhase(CancellationToken token)
    {
            token.ThrowIfCancellationRequested();
            using RegistryKey hive = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? parent = hive.OpenSubKey(
                @"SOFTWARE\Policies\Microsoft\SQMClient", writable: true);
            if (parent is null) return;
            using (RegistryKey? leaf = parent.OpenSubKey("Windows", writable: false))
            {
                if (leaf is null) return;
                string[] names = leaf.GetValueNames();
                bool hasExpected = names.Contains(
                    CeipValueName, StringComparer.OrdinalIgnoreCase) &&
                    leaf.GetValueKind(CeipValueName) == RegistryValueKind.DWord &&
                    leaf.GetValue(CeipValueName, null,
                        RegistryValueOptions.DoNotExpandEnvironmentNames) is int value &&
                    value == 0;
                if (!CanRemoveOwnedCeipKey(false, true, names.Length,
                        leaf.GetSubKeyNames().Length != 0, hasExpected))
                    throw new InvalidOperationException(
                        "Původně neexistující CEIP klíč nyní obsahuje cizí data; nebude odstraněn.");
            }
            token.ThrowIfCancellationRequested();
            // A nonrecursive deletion cannot destroy child registry subtrees.
            parent.DeleteSubKey("Windows", throwOnMissingSubKey: false);
            using RegistryKey? after = parent.OpenSubKey("Windows", writable: false);
            if (after is not null)
                throw new IOException("Windows nepotvrdil obnovení původní absence CEIP klíče.");
    }
}

