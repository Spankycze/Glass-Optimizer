using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void RemoveGalleryKeyPhase(string path, bool originallyExisted, CancellationToken ct)
    {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            int slash = path.LastIndexOf('\\');
            string parentPath = path[..slash];
            string childName = path[(slash + 1)..];
            using RegistryKey? parent = root.OpenSubKey(parentPath, writable: true);
            if (parent is null) return;
            using (RegistryKey? child = parent.OpenSubKey(childName, writable: false))
            {
                if (child is null) return;
                if (!CanDeleteGalleryNamespace(
                        originallyExisted, true,
                        child.GetValueNames().Length > 0, child.GetSubKeyNames().Length > 0))
                    throw new InvalidOperationException(
                        "Gallery obsahuje cizí nebo nově vzniklá data; mazání je zablokováno.");
            }

            ct.ThrowIfCancellationRequested();
            // Nonrecursive deletion refuses unexpected children even if a
            // second process modified the registry after inspection.
            parent.DeleteSubKey(childName, throwOnMissingSubKey: false);
            using RegistryKey? after = parent.OpenSubKey(childName, writable: false);
            if (after is not null)
                throw new IOException("Windows nepotvrdil odebrání Gallery.");
    }
}

