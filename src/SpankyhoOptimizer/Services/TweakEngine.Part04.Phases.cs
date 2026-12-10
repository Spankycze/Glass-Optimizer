using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{

    private static void DetectRegistryHivePhase(TweakDefinition[] tweaks, HardwareSnapshot? hardwareSnapshot, CancellationToken token, bool resetPending, RegistryKey baseKey)
    {
        using (baseKey)
        foreach (var pathGroup in tweaks.GroupBy(x => x.RegistryPath!, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (pathGroup.Key.Contains('\0')) throw new ArgumentException("Registry cesta obsahuje neplatný znak.");
                using RegistryKey? key = baseKey.OpenSubKey(pathGroup.Key, writable: false);
                foreach (var tweak in pathGroup)
                {
                    token.ThrowIfCancellationRequested();
                    var compatibility = TweakCompatibilityService.CheckWithSnapshot(tweak, hardwareSnapshot);
                    if (!compatibility.Supported)
                    {
                        tweak.Status = "Nepodporováno • " + compatibility.Reason;
                        tweak.ExecutionState = TweakExecutionState.Unsupported;
                        tweak.IsLoaded = false; tweak.LastVerifiedUtc = null;
                        continue;
                    }
                    tweak.IsBusy = true;
                    try
                    {
                        if (tweak.RegistryValueName!.Contains('\0')) throw new ArgumentException("Název registry hodnoty obsahuje neplatný znak.");
                        object? raw = key?.GetValue(tweak.RegistryValueName!);
                        // The boxed return type already carries the registry
                        // kind: only a DWORD comes back as int, so a second
                        // query for GetValueKind asked the same key twice.
                        bool value = raw is int dword && dword == tweak.RegistryEnabledValue!.Value;
                        ApplyDetectedState(tweak, value, resetPending);
                    }
                    catch (Exception ex) { InvalidateDetection(tweak, ex); }
                    finally { tweak.IsBusy = false; }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { foreach (var tweak in pathGroup) InvalidateDetection(tweak, ex); }
        }
    }
}
