using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void RemoveOwnedClassicMenuLeafPhase(ClassicMenuReceipt receipt, CancellationToken token)
    {
            token.ThrowIfCancellationRequested();
            using RegistryKey hive = RegistryKey.OpenBaseKey(
                RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? clsid = hive.OpenSubKey(ClassicMenuRoot, writable: true);
            if (clsid is null) return;

            using (RegistryKey? leaf = clsid.OpenSubKey(ClassicMenuLeaf, writable: false))
            {
                if (leaf is not null)
                {
                    string[] valueNames = leaf.GetValueNames();
                    bool hasOtherValues = valueNames.Any(name => name.Length != 0);
                    bool hasChildren = leaf.GetSubKeyNames().Length != 0;
                    if (!CanRemoveClassicMenuLeaf(
                            IsClassicMenuEnabled(leaf),
                            hasOtherValues, hasChildren))
                        throw new InvalidOperationException(
                            "Klíč klasického menu obsahuje cizí úpravy; nebude odstraněn.");
                }
            }

            // If we created the CLSID itself, never erase new user content.
            if (!receipt.RootExisted &&
                (clsid.GetValueNames().Length > 0 ||
                 clsid.GetSubKeyNames().Any(name =>
                     !string.Equals(name, ClassicMenuLeaf,
                         StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException(
                    "CLSID obsahuje další nastavení; automatické odstranění je zablokováno.");

            if (clsid.OpenSubKey(ClassicMenuLeaf, false) is { } disposable)
            {
                disposable.Dispose();
                clsid.DeleteSubKey(ClassicMenuLeaf, throwOnMissingSubKey: false);
            }
            if (!receipt.RootExisted)
            {
                if (clsid.GetValueNames().Length != 0 ||
                    clsid.GetSubKeyNames().Length != 0)
                    throw new IOException("CLSID obsahuje další nastavení; nelze jej odstranit.");
            }
            // The CLSID handle must be closed before deleting its key.
            clsid.Close();
            if (!receipt.RootExisted)
                hive.DeleteSubKey(ClassicMenuRoot, throwOnMissingSubKey: false);
            using RegistryKey? after = hive.OpenSubKey(ClassicMenuPath, false);
            if (after is not null)
                throw new IOException("Klíč klasického menu zůstal aktivní.");
    }
}

