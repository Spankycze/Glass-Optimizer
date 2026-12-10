using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static void BackupIdentityPhaseBPhase(string id, string path, RegistryBackupValue saved)
    {
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupTargetIdentity(
            id, RegistryHive.LocalMachine, path, "Enabled",
            saved with { Hive = "UnknownHive" })), "invalid saved hive");

        // 10. Missing target metadata is rejected rather than defaulted.
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupTargetIdentity(
            id, RegistryHive.LocalMachine, path, "",
            saved)), "missing target value");

        // 11. Whitespace ID is never an acceptable snapshot key.
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupTargetIdentity(
            " ", RegistryHive.LocalMachine, path, "Enabled", saved)), "invalid id");

        // 12. Missing snapshot fails without side effects.
        bool missingSnapshotRejected = false;
        try
        {
            ValidateBackupTargetIdentity(
                id, RegistryHive.LocalMachine, path, "Enabled", null!);
        }
        catch (ArgumentNullException) { missingSnapshotRejected = true; }
        IdentitySmokeCheck(missingSnapshotRejected, "null snapshot");
    }
}
