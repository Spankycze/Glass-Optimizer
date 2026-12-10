using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static (RegistryValueKind Kind, object? Original) DecodeOriginalSnapshotPhase(
        RegistryBackupValue value)
    {
        if (!value.Existed)
        {
            if (value.Kind != nameof(RegistryValueKind.None) ||
                !string.IsNullOrEmpty(value.ValueBase64))
                throw new InvalidDataException(
                    "Záloha původně neexistující registry hodnoty je neplatná.");
            return (RegistryValueKind.None, null);
        }
        if (value.KeyExisted == false || string.IsNullOrWhiteSpace(value.ValueBase64))
            throw new InvalidDataException(
                "Záloha původní registry hodnoty je neúplná.");
        SerializableRegistryValue? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<SerializableRegistryValue>(
                Convert.FromBase64String(value.ValueBase64));
        }
        // Same contract as below: a torn or hand-edited backup line is rejected
        // as typed, identifiable corrupt data, never as a raw decoder exception.
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new InvalidDataException(
                "Záloha registry " + value.Key + ": encoded původní hodnotu nelze dekódovat.", ex);
        }
        if (snapshot is null)
            throw new InvalidDataException("Registry záloha obsahuje neplatná data.");
        if (!Enum.TryParse(snapshot.Kind, out RegistryValueKind kind) ||
            !Enum.IsDefined(kind) ||
            kind is RegistryValueKind.None or RegistryValueKind.Unknown ||
            snapshot.Kind != value.Kind)
            throw new InvalidDataException("Záloha má neplatný registry datový typ.");
        object? original;
        try { original = Denormalize(kind, snapshot.Value); }
        // A DWORD row whose stored text is not a number used to escape here as a
        // bare FormatException naming no entry; the restore paths promise a
        // typed, identifiable rejection of corrupt backup data. Overflow is the
        // other half of that same defect: text that is numeric but outside the
        // signed range throws OverflowException, not FormatException, so it left
        // the decoder as an anonymous framework error on the write path.
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new InvalidDataException(
                "Záloha registry " + value.Key + ": uložená hodnota neodpovídá deklarovanému typu " + kind + ".", ex);
        }
        return (kind, original);
    }
}

