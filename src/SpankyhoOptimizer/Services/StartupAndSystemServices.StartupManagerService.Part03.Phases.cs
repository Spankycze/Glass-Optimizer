using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    private static void CheckRegistryMoveCollisionCases()
    {
        string[] existing = { "Spotify", "Notion" };
        RequireVacantRegistryTarget(existing, "DifferentApp");
        int rejected = 0;
        foreach (string colliding in new[] { "Spotify", "SPOTIFY", "notion" })
        {
            try { RequireVacantRegistryTarget(existing, colliding); }
            catch (InvalidOperationException) { rejected++; }
        }
        if (rejected != 3)
            throw new InvalidOperationException(
                "Startup registry move would overwrite an existing active/disabled entry.");

        // v16.183: the collision check must use OpenSubKey first, without
        // invoking CreateSubKey for a pre-existing destination. Pure synthetic
        // IDisposable handles stand in for registry keys; no OS key is opened.
        int createdDuringCollision = 0;
        using var occupiedHandle = new MemoryStream();
        bool collisionRejected = false;
        try
        {
            _ = OpenVacantRegistryMoveTarget(
                () => occupiedHandle,
                () => { createdDuringCollision++; return new MemoryStream(); },
                _ => new[] { "SPOTIFY", "Notion" }, "Spotify");
        }
        catch (InvalidOperationException) { collisionRejected = true; }
        if (!collisionRejected || createdDuringCollision != 0 ||
            occupiedHandle.CanRead)
            throw new InvalidOperationException(
                "Existing startup collision created target or leaked registry handle.");

        int createsForMissingKey = 0;
        using var createdHandle = new MemoryStream();
        var admitted = OpenVacantRegistryMoveTarget(
            () => (MemoryStream?)null,
            () => { createsForMissingKey++; return createdHandle; },
            _ => Array.Empty<string>(), "Spotify");
        if (createsForMissingKey != 1 || !ReferenceEquals(admitted, createdHandle) ||
            !admitted.CanRead)
            throw new InvalidOperationException(
                "Missing startup registry destination was not created exactly once.");
    }

    private static void CheckRegistryMoveLateCollisionCases()
    {
        // v16.184: the destination may be populated after GetValueNames()
        // but before SetValue, and an unrelated user can remove the source
        // before our own DeleteValue. Neither scenario authorizes rollback
        // to overwrite somebody else's choice. No registry operations.
        RequireVacantRegistryTargetAtWrite(Array.Empty<string>(), null, "Spotify");
        bool lateTargetOccupied = false;
        try
        {
            RequireVacantRegistryTargetAtWrite(
                Array.Empty<string>(), "external-override.exe", "Spotify");
        }
        catch (InvalidOperationException) { lateTargetOccupied = true; }
        bool newlyEnumeratedCollision = false;
        try
        {
            RequireVacantRegistryTargetAtWrite(
                new[] { "SPOTIFY" }, null, "Spotify");
        }
        catch (InvalidOperationException) { newlyEnumeratedCollision = true; }
        if (!lateTargetOccupied || !newlyEnumeratedCollision ||
            MayRecreateStartupSourceDuringRollback(false, null) ||
            MayRecreateStartupSourceDuringRollback(false, "old.exe") ||
            MayRecreateStartupSourceDuringRollback(true, "user-new.exe") ||
            !MayRecreateStartupSourceDuringRollback(true, null))
            throw new InvalidOperationException(
                "Registry startup rollback would resurrect an external deletion or overwrite the target.");
    }

    private static void CheckRegistryMoveStrictDeleteCases()
    {
        // v16.185: native DeleteValue must throw if another process
        // removed the source between readback and our own deletion.
        // Only an ACTUALLY completed strict delete grants rollback rights.
        var syntheticSource = new Dictionary<string, string>
        {
            ["Spotify"] = "original.exe"
        };
        bool sourceWasDeletedByUs = false, strictMissingRejected = false;
        syntheticSource.Remove("Spotify"); // external user removed it
        try
        {
            sourceWasDeletedByUs = CompleteStrictStartupSourceDelete(
                throwOnMissing =>
                {
                    if (!syntheticSource.Remove("Spotify") && throwOnMissing)
                        throw new ArgumentException("Synthetic source is already gone.");
                });
        }
        catch (ArgumentException) { strictMissingRejected = true; }
        if (!strictMissingRejected || sourceWasDeletedByUs ||
            MayRecreateStartupSourceDuringRollback(
                sourceWasDeletedByUs, syntheticSource.GetValueOrDefault("Spotify")))
            throw new InvalidOperationException(
                "Strict registry source delete treated an external deletion as our own.");

        syntheticSource["Spotify"] = "original.exe";
        sourceWasDeletedByUs = CompleteStrictStartupSourceDelete(
            throwOnMissing =>
            {
                if (!syntheticSource.Remove("Spotify") && throwOnMissing)
                    throw new ArgumentException("Synthetic source is absent.");
            });
        if (!sourceWasDeletedByUs || syntheticSource.ContainsKey("Spotify") ||
            !MayRecreateStartupSourceDuringRollback(
                sourceWasDeletedByUs, syntheticSource.GetValueOrDefault("Spotify")))
            throw new InvalidOperationException(
                "Strict registry source delete did not grant legitimate rollback rights.");
    }
}

