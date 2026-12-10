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

    private static void RestoreGalleryEntryPhase(string path, bool originallyExisted, CancellationToken ct)
    {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? existing = root.OpenSubKey(path, writable: false);
            if (originallyExisted)
            {
                if (existing is not null)
                {
                    // Someone else may have recreated or edited the key.
                    // Never truncate it or replace its values.
                    return;
                }
                using RegistryKey key = root.CreateSubKey(path, writable: true)
                    ?? throw new IOException("Nelze obnovit původní Gallery.");
                using RegistryKey? check = root.OpenSubKey(path, writable: false);
                if (check is null)
                    throw new IOException("Windows nepotvrdil obnovení Gallery.");
            }
            else if (existing is not null)
            {
                // The app never creates originally-absent keys; this is an
                // externally added namespace entry and must be preserved.
                throw new InvalidOperationException(
                    "Gallery před úpravou neexistovala, ale nyní ji vytvořil jiný software.");
            }
    }
}

