using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static void RestoreOriginalEntryPhase(OriginalValue entry, bool exists, bool dword, int current)
    {
        if (AudioEnhancementsOwnershipPolicy.SelectRestore(exists, dword, current) !=
            AudioOwnedRestoreDecision.RestoreOriginal) return;

        using var key = Registry.LocalMachine.OpenSubKey(entry.Path, writable: true);
        if (key == null)
            throw new InvalidOperationException(
                "Audio Enhancements: zařízení zmizelo během obnovy; záznam zachován.");
        exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
        dword = exists && key.GetValueKind(Property) == RegistryValueKind.DWord;
        current = dword ? Convert.ToInt32(key.GetValue(Property)) : 0;
        if (AudioEnhancementsOwnershipPolicy.SelectRestore(exists, dword, current) !=
            AudioOwnedRestoreDecision.RestoreOriginal) return;

        if (entry.Existed) key.SetValue(Property, entry.Value, RegistryValueKind.DWord);
        else key.DeleteValue(Property, throwOnMissingValue: false);

        bool afterExists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
        if (afterExists != entry.Existed ||
            (entry.Existed && (key.GetValueKind(Property) != RegistryValueKind.DWord ||
                               Convert.ToInt32(key.GetValue(Property)) != entry.Value)))
            throw new InvalidOperationException(
                "Zvukové nastavení nebylo bezpečně obnoveno: " + entry.Path);
    }
}
