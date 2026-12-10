using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task ApplySpeechModelOffAsyncPhase(CancellationToken ct)
    {
        SpeechModelOriginal original = await ReadSpeechModelReceiptAsync(ct)
            .ConfigureAwait(false);
        SpeechModelOriginal current = InspectSpeechModel();
        if (!SpeechModelMatches(original, current))
        {
            if (!current.ValueExisted || current.Value != 0)
                throw new InvalidOperationException(
                    "Speech model byl mezitím změněn mimo Optimizer; změna je zablokována.");

            if (!original.KeyExisted)
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(SpeechModelKey, false);
                if (!HasOnlyOwnedSpeechModelValue(key))
                    throw new InvalidOperationException(
                        "Klíč řeči obsahuje cizí hodnoty nebo podklíče.");
            }
            return; // Repeat ON: originally recorded state remains immutable.
        }

        ct.ThrowIfCancellationRequested();
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey keyToWrite = baseKey.CreateSubKey(SpeechModelKey, writable: true)
            ?? throw new IOException("Není možné upravit zásadu speech modelu.");
        keyToWrite.SetValue(SpeechModelValueName, 0, RegistryValueKind.DWord);
        ct.ThrowIfCancellationRequested();
        if (keyToWrite.GetValueKind(SpeechModelValueName) != RegistryValueKind.DWord ||
            keyToWrite.GetValue(SpeechModelValueName, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is not int value || value != 0)
            throw new IOException("Windows nepotvrdil AllowSpeechModelUpdate DWORD 0.");
    }
}

