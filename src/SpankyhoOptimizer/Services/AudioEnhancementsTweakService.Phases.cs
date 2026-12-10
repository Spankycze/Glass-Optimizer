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

/// <summary>
/// Explicit per-device audio SysFx choice. Saves original endpoint values
/// before writing and only reverses modifications still owned by this app.
/// No change is made merely by opening System Tweaks.
/// </summary>

internal static partial class AudioEnhancementsTweakService
{

    private static bool DisableExistingJournalPhase(CancellationToken token)
    {
        if (File.Exists(JournalPath))
        {
            // Never replace an outstanding rollback journal with a new baseline.
            OriginalValue[] pending = ReadJournal();
            if (pending.Length == 0)
                throw new InvalidOperationException("Chybí platný záznam pro obnovení Audio Enhancements.");

            // Audio endpoints may have been connected since the initial ON.
            // Extend the saved originals durably BEFORE changing any new
            // endpoint; never silently report success while leaving it enabled.
            var recorded = new HashSet<string>(
                pending.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            var added = new List<OriginalValue>();
            foreach (string path in EnumerateEndpoints(token))
            {
                token.ThrowIfCancellationRequested();
                if (recorded.Contains(path)) continue;
                bool exists;
                int original;
                RustNativeCore.RegistryValueReading? snapshotReading = RustNativeCore.TryReadRegistryValue(
                    RegistryHive.LocalMachine, RegistryView.Registry64, path, Property);
                if (snapshotReading is { } answer)
                {
                    exists = answer.Present;
                    if (exists && answer.Kind != (int)RegistryValueKind.DWord)
                        throw new InvalidOperationException("Nové zvukové zařízení používá nepodporovaný typ efektů.");
                    original = exists ? Convert.ToInt32(answer.Value) : 0;
                }
                else
                {
                    using var key = Registry.LocalMachine.OpenSubKey(path);
                    if (key == null) continue;
                    exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
                    if (exists && key.GetValueKind(Property) != RegistryValueKind.DWord)
                        throw new InvalidOperationException("Nové zvukové zařízení používá nepodporovaný typ efektů.");
                    original = exists ? Convert.ToInt32(key.GetValue(Property)) : 0;
                }
                if (!AudioEnhancementsOwnershipPolicy.NeedsNewEndpointSnapshot(
                        false, exists, original)) continue;
                added.Add(new OriginalValue(path, exists, original));
            }

            HashSet<string>? freshlyCapturedPaths = added.Count == 0 ? null :
                new HashSet<string>(added.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            if (added.Count != 0)
            {
                if (pending.Length + added.Count > 1024)
                    throw new InvalidOperationException("Audio Enhancements: příliš mnoho zvukových zařízení.");
                var expanded = new OriginalValue[pending.Length + added.Count];
                Array.Copy(pending, expanded, pending.Length);
                added.CopyTo(expanded, pending.Length);
                // Refuse inaccessible endpoint writes before enlarging the
                // recovery journal. Do not touch the live audio registry.
                PreflightWriteAccess(expanded, token, freshlyCapturedPaths);
                // Reuses the project's atomic, flush-to-disk replace path.
                AtomicFileService.WriteText(JournalPath, JsonSerializer.Serialize(expanded));
                pending = expanded;
            }
            if (added.Count == 0) PreflightWriteAccess(pending, token);
            ApplyOwned(pending, token);
            return true;
        }
        return false;
    }
}

