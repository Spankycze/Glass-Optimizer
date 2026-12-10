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

    private static void PreflightWriteAccessPhase(IEnumerable<OriginalValue> entries, CancellationToken token,
        IReadOnlySet<string>? freshlyCapturedPaths = null)
    {
        foreach (OriginalValue entry in entries)
        {
            token.ThrowIfCancellationRequested();
            // Read before requesting write permission: endpoints already in
            // our desired state need no writable registry handle.
            using var read = OpenPreflightRead(entry.Path);
            if (read == null) continue; // Device unplugged meanwhile.
            bool exists = read.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
            if (exists && read.GetValueKind(Property) != RegistryValueKind.DWord)
                throw new InvalidOperationException("Audio Enhancements: zvukové zařízení změnilo typ nastavení.");
            int current = exists ? Convert.ToInt32(read.GetValue(Property)) : 0;
            // This endpoint's original was just captured, but no write-ahead
            // journal has been created/extended yet. If a driver externally
            // disabled it meanwhile, refuse to claim that value as our own.
            AudioOwnedWriteDecision decision =
                freshlyCapturedPaths?.Contains(entry.Path) == true
                    ? AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                        entry.Existed, entry.Value, exists, current)
                    : AudioEnhancementsOwnershipPolicy.SelectApply(
                        entry.Existed, entry.Value, exists, current);
            if (decision == AudioOwnedWriteDecision.Conflict)
                throw new InvalidOperationException("Audio Enhancements: mezitím došlo ke změně jinou aplikací.");
            if (decision != AudioOwnedWriteDecision.Apply) continue;
            try
            {
                using var writable = Registry.LocalMachine.OpenSubKey(entry.Path, writable: true);
                // A removed device can disappear between enumeration and open.
                if (writable == null) continue;
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException(
                    "Windows nepovolil zápis do nastavení efektů zařízení (" +
                    DescribeEndpoint(entry.Path) + "). " +
                    "Další změny nebyly zahájeny; oprávnění výrobce/Windows nepřebíráme.", ex);
            }
            catch (System.Security.SecurityException ex)
            {
                throw new UnauthorizedAccessException(
                    "Windows zablokoval přístup k chráněnému nastavení zařízení (" +
                    DescribeEndpoint(entry.Path) + "). Další změny nebyly zahájeny.", ex);
            }
        }
    }
}

