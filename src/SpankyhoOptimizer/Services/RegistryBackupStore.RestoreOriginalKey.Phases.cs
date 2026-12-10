using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static bool RestoreOriginallyMissingValuePhase(RegistryKey baseKey, RegistryBackupValue original, int? expectedAppliedDword, RegistryKey? existing, MissingValueRestoreAction action)
    {
        switch (action)
        {
            case MissingValueRestoreAction.AlreadyRestored:
                return true;

            case MissingValueRestoreAction.Refuse:
                throw new InvalidOperationException(
                    "Původně neexistující registry hodnota nebo klíč byly změněny. " +
                    "Bezpečné obnovení by mohlo odstranit cizí data.");

            case MissingValueRestoreAction.RemoveOnlyValue:
                using (RegistryKey? writable =
                    baseKey.OpenSubKey(original.Path, writable: true))
                {
                    if (writable is null)
                        throw new IOException("Registry klíč zmizel před obnovou.");
                    if (expectedAppliedDword is not null &&
                        CheckCurrentAppliedDword(writable, original.Name, expectedAppliedDword) != true)
                        throw new InvalidOperationException(
                            "Cizí změna DWORD: původní registry hodnota nebude odstraněna.");
                    writable.DeleteValue(original.Name, throwOnMissingValue: false);
                    if (writable.GetValueNames().Contains(
                            original.Name, StringComparer.OrdinalIgnoreCase))
                        throw new IOException(
                            "Windows nepotvrdil odstranění původně neexistující hodnoty.");
                }
                return true;

            case MissingValueRestoreAction.RemoveOwnedLeaf:
                // Parent must have been absent in the original captured state.
                // Do not touch siblings or use recursive tree deletion.
                int split = original.Path.LastIndexOf('\\');
                if (split <= 0 || split == original.Path.Length - 1)
                    throw new InvalidDataException("Neplatná cesta původního registry klíče.");

                // Close the leaf handle before attempting nonrecursive deletion.
                existing?.Close();

                using (RegistryKey? parent =
                    baseKey.OpenSubKey(original.Path[..split], writable: true))
                {
                    if (parent is null)
                        throw new InvalidOperationException(
                            "Nadřazený registry klíč byl změněn.");
                    string leaf = original.Path[(split + 1)..];
                    // Re-check immediately before deletion to refuse an added value
                    // or child (and let DeleteSubKey reject late child subkeys).
                    using (RegistryKey? fresh = parent.OpenSubKey(leaf, writable: false))
                    {
                        if (fresh is null)
                            throw new IOException(
                                "Registry klíč zmizel před ověřením obnovení.");
                        // One enumeration: the same array carries the count and the name.
                        string[] names = fresh.GetValueNames();
                        bool oneValue = names.Length == 1 &&
                            names.Contains(
                                original.Name, StringComparer.OrdinalIgnoreCase) &&
                            CheckCurrentAppliedDword(
                                fresh, original.Name, expectedAppliedDword) == true;
                        if (!oneValue || fresh.GetSubKeyNames().Length != 0)
                            throw new InvalidOperationException(
                                "Registry klíč obsahuje cizí data; odstranění zablokováno.");
                    }

                    parent.DeleteSubKey(leaf, throwOnMissingSubKey: false);
                    using RegistryKey? after = parent.OpenSubKey(leaf, writable: false);
                    if (after is not null)
                        throw new IOException(
                            "Windows nepotvrdil obnovení původně nepřítomného klíče.");
                }
                return true;

            default:
                throw new InvalidOperationException("Neznámý plán obnovy registru.");
        }
    }
}
