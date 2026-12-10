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

    private static void RestoreOriginallyAbsentExplorerHomePhase(CancellationToken ct)
    {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(
                RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? parent = root.OpenSubKey(@"Software\Classes\CLSID", writable: true);
            if (parent is null) return;
            using (RegistryKey? child = parent.OpenSubKey(ExplorerHomeClsid, writable: false))
            {
                if (child is null) return;
                var names = child.GetValueNames();
                bool ownsOnlyPin = names.Length == 1 &&
                    string.Equals(names[0], ExplorerHomePinned, StringComparison.OrdinalIgnoreCase) &&
                    HasExpectedExplorerHomePinValue(child);
                if (!CanRemoveExplorerHomeKey(false, true,
                        ownsOnlyPin, names.Length != 1,
                        child.GetSubKeyNames().Length != 0))
                    throw new InvalidOperationException(
                        "Explorer Home obsahuje cizí změny; původně neexistující klíč nelze smazat.");
            }
            ct.ThrowIfCancellationRequested();
            // DeleteSubKey is nonrecursive; if another process added a subkey
            // after readback, this operation fails rather than deleting it.
            parent.DeleteSubKey(ExplorerHomeClsid, throwOnMissingSubKey: false);
            using RegistryKey? after = parent.OpenSubKey(ExplorerHomeClsid, false);
            if (after is not null)
                throw new IOException("Explorer Home původní stav nebyl obnoven.");
    }
}

