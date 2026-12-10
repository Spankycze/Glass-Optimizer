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

    private static void ApplyOwnedPhase(IEnumerable<OriginalValue> entries, CancellationToken token)
    {
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            // A saved audio endpoint can disappear after device unplugging.
            // Its original is still journaled; do not fail the whole batch.
            // An actual access-denied error still propagates and rolls back.
            // Read-only first. Repeated requests for already-disabled devices
            // must not require the protected FxProperties write permission.
            RustNativeCore.RegistryValueReading? preReading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.LocalMachine, RegistryView.Registry64, entry.Path, Property);
            bool exists;
            int current;
            if (preReading is { } answer)
            {
                exists = answer.Present;
                if (exists && answer.Kind != (int)RegistryValueKind.DWord)
                    throw new InvalidOperationException("Zvukové nastavení změnilo typ.");
                current = exists ? Convert.ToInt32(answer.Value) : 0;
            }
            else
            {
                using var read = Registry.LocalMachine.OpenSubKey(entry.Path);
                if (read == null) continue;
                exists = read.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
                if (exists && read.GetValueKind(Property) != RegistryValueKind.DWord)
                    throw new InvalidOperationException("Zvukové nastavení změnilo typ.");
                current = exists ? Convert.ToInt32(read.GetValue(Property)) : 0;
            }
            AudioOwnedWriteDecision decision = AudioEnhancementsOwnershipPolicy.SelectApply(
                entry.Existed, entry.Value, exists, current);
            if (decision == AudioOwnedWriteDecision.Conflict)
                throw new InvalidOperationException("Zvukové nastavení mezitím upravila jiná aplikace.");
            if (decision == AudioOwnedWriteDecision.AlreadyApplied) continue;
            using var key = OpenApplyWrite(entry.Path);
            if (key == null) continue;
            // Check again after opening for writes to avoid clobbering an
            // endpoint changed concurrently by Windows or the vendor driver.
            exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
            if (exists && key.GetValueKind(Property) != RegistryValueKind.DWord)
                throw new InvalidOperationException("Zvukové nastavení změnilo typ.");
            current = exists ? Convert.ToInt32(key.GetValue(Property)) : 0;
            decision = AudioEnhancementsOwnershipPolicy.SelectApply(
                entry.Existed, entry.Value, exists, current);
            if (decision == AudioOwnedWriteDecision.Conflict)
                throw new InvalidOperationException("Zvukové nastavení mezitím upravila jiná aplikace.");
            if (decision == AudioOwnedWriteDecision.AlreadyApplied) continue;
            try { key.SetValue(Property, 1, RegistryValueKind.DWord); }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    "Audio Enhancements: zápis zamítnut u zařízení (" +
                    DescribeEndpoint(entry.Path) + "). Záznam obnovy zůstává zachován.", ex);
            }
            catch (System.Security.SecurityException ex)
            {
                throw new UnauthorizedAccessException(
                    "Audio Enhancements: chráněný zápis zamítnut u zařízení (" +
                    DescribeEndpoint(entry.Path) + "). Záznam obnovy zůstává zachován.", ex);
            }
            if (Convert.ToInt32(key.GetValue(Property)) != 1)
                throw new InvalidOperationException("Ověření změny Audio Enhancements selhalo.");
        }
    }
}

