using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class CatalogService
{

    private static TweakDefinition DriverStartTweakPhase(string service, string label, string reason, bool recommended, TweakRisk risk, string path, string id)
    {
        return new TweakDefinition
        {
            Id = id,
            Section = "components",
            Group = "Ovladače",
            Name = label,
            Description = reason,
            Recommended = recommended,
            Risk = risk,
            RestartRequired = true,
            Impact = "Nízký",
            HardwareScope = DriverHardwareScope(service),
            TechnicalTarget = $"Registry: HKLM\\{path}\\Start -> 4",
            RequiresAdmin = true,
            RegistryHive = RegistryHive.LocalMachine,
            RegistryPath = path,
            RegistryValueName = "Start",
            RegistryEnabledValue = 4,
            RevertMode = "OriginalRegistryValue",
            RevertAsync = async ct =>
            {
                if (!await TweakFactory.Backups.RestoreAsync(id, ct).ConfigureAwait(false))
                    throw new InvalidOperationException("Pro tento driver tweak není uložená původní hodnota.");
            },
            DetectAsync = ct =>
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, false);
                return Task.FromResult(key != null && Convert.ToInt32(key.GetValue("Start", -1)) == 4);
            },
SetAsync = async (on, ct) =>
            {
                if (on) await TweakFactory.Backups.SaveOriginalAsync(id, RegistryHive.LocalMachine, path, "Start", ct).ConfigureAwait(false);
                if (!on && await TweakFactory.Backups.RestoreAsync(id, ct).ConfigureAwait(false)) return;
                ct.ThrowIfCancellationRequested();
                // TweakEngine already executes this on a thread-pool slot, so the
                // extra Task.Run hop only added a second scheduler dispatch per
                // driver toggle (one per page render across ~20 drivers).
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, true) ?? throw new PlatformNotSupportedException($"Driver service {service} v tomto systemu není přítomný.");
                int original = Convert.ToInt32(key.GetValue("Start", 3));
                int desired = on ? 4 : 3;
                key.SetValue("Start", desired, RegistryValueKind.DWord);
if (Convert.ToInt32(key.GetValue("Start", -1)) != desired)
                {
                    key.SetValue("Start", original, RegistryValueKind.DWord);
                    throw new InvalidOperationException($"Read-back driveru {service} nepotvrdil Start={desired}; původní hodnota byla obnovena.");
                }
            }
        };
    }
}
