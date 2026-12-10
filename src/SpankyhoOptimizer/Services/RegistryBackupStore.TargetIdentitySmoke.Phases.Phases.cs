using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static void BackupIdentityPhaseCPhase(string id, string path, TweakDefinition[] first, System.Collections.Generic.Dictionary<string, RegistryBackupValue> empty, System.Collections.Generic.Dictionary<string, RegistryBackupValue> existing)
    {
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupBatchIdentities(new[]
            {
                first[0], IdentitySmokeTweak(id, RegistryHive.CurrentUser, path, "Enabled")
            }, empty)), "batch hive collision");

        // 19. Existing historical snapshot mismatch blocks an ENTIRE batch.
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupBatchIdentities(new[]
            {
                first[1], IdentitySmokeTweak(id, RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Different", "Enabled")
            }, existing)) && existing.Count == 1, "existing snapshot collision");

        // 20. A case-insensitive duplicate is the same ID, not a second one.
        ValidateBackupBatchIdentities(new[]
            {
                first[0], IdentitySmokeTweak("GT.SMOKE.IDENTITY", RegistryHive.LocalMachine,
                    @"software\policies\example", "enabled")
            }, empty);
        IdentitySmokeCheck(true, "duplicate ID normalization");

        // 21. Invalid ID in a batch fails before any registry scan.
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupBatchIdentities(
            new[] { IdentitySmokeTweak(" ", RegistryHive.LocalMachine, path, "Enabled") },
            empty)), "batch blank id");

        // 22. A definition missing its actual target is refused.
        IdentitySmokeCheck(IdentitySmokeRejected(() => ValidateBackupBatchIdentities(
            new[] { IdentitySmokeTweak("other", RegistryHive.LocalMachine, path, "") },
            empty)), "batch missing target");

        // 23. Null batch argument must be explicitly rejected.
        bool nullBatchRejected = false;
        try { ValidateBackupBatchIdentities(null!, empty); }
        catch (ArgumentNullException) { nullBatchRejected = true; }
        IdentitySmokeCheck(nullBatchRejected, "null batch rejected");

        // 24. Null lookup must not be treated as an empty backup set.
        bool nullLookupRejected = false;
        try { ValidateBackupBatchIdentities(first, null!); }
        catch (ArgumentNullException) { nullLookupRejected = true; }
        IdentitySmokeCheck(nullLookupRejected, "null lookup rejected");
    }
}
