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

    private static void DisableCorePhase2(CancellationToken token, System.Collections.Generic.List<OriginalValue> originals)
    {
        foreach (string path in EnumerateEndpoints(token))
        {
            token.ThrowIfCancellationRequested();
            RustNativeCore.RegistryValueReading? captureReading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.LocalMachine, RegistryView.Registry64, path, Property);
            bool exists;
            int original;
            if (captureReading is { } answer)
            {
                exists = answer.Present;
                if (exists && answer.Kind != (int)RegistryValueKind.DWord)
                    throw new InvalidOperationException("Audio endpoint používá jiný typ FxProperties.");
                original = exists ? Convert.ToInt32(answer.Value) : 0;
            }
            else
            {
                using var key = Registry.LocalMachine.OpenSubKey(path);
                if (key == null) continue;
                exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
                if (exists && key.GetValueKind(Property) != RegistryValueKind.DWord)
                    throw new InvalidOperationException("Audio endpoint používá jiný typ FxProperties.");
                original = exists ? Convert.ToInt32(key.GetValue(Property)) : 0;
            }
            if (exists && original == 1) continue; // Already disabled outside this app.
            originals.Add(new OriginalValue(path, exists, original));
        }
        DisableCorePhase(token, originals);
    }
}
