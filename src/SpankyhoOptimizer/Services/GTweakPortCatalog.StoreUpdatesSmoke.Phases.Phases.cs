using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckStoreDefinitionCasesPhase(StoreUpdateOriginal absent, StoreUpdateOriginal automatic, StoreUpdateOriginal other)
    {
        StoreUpdatesSmokeCheck(other.Value == 3, "other original DWORD");

        // 7-9. Reject foreign, inconsistent, malformed ownership receipts.
        bool malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|foreign|1|1|4"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "foreign receipt");
        malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|gt.sys.storeautoupdate|0|1|4"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "impossible original key state");
        malformed = false;
        try { _ = DecodeStoreUpdateOriginal("store-autoupdate-original-v1|gt.sys.storeautoupdate|1|1|NaN"); }
        catch (InvalidDataException) { malformed = true; }
        StoreUpdatesSmokeCheck(malformed, "invalid value snapshot");

        // 10. Disabled policy is only exact DWORD=2, not a string or missing.
        StoreUpdatesSmokeCheck(IsStoreUpdatePolicyDisabled(true, RegistryValueKind.DWord, 2) &&
              !IsStoreUpdatePolicyDisabled(true, RegistryValueKind.String, "2") &&
              !IsStoreUpdatePolicyDisabled(true, RegistryValueKind.DWord, 4) &&
              !IsStoreUpdatePolicyDisabled(false, RegistryValueKind.None, null),
              "strict policy type and value");

        // 11. No deletion of foreign values/subkeys or non-owned Store keys.
        StoreUpdatesSmokeCheck(CanDeleteOwnedStorePolicyKey(false, false, 0, false, false) &&
              CanDeleteOwnedStorePolicyKey(false, true, 1, false, true) &&
              !CanDeleteOwnedStorePolicyKey(true, true, 1, false, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 1, true, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 2, false, true) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 0, false, false) &&
              !CanDeleteOwnedStorePolicyKey(false, true, 1, false, false),
              "owned key deletion guard");

        // 12. Exact original state comparison is idempotent and detects
        // any externally added key or changed setting.
        StoreUpdatesSmokeCheck(StoreOriginalMatches(automatic, new StoreUpdateOriginal(true, true, 4)) &&
              !StoreOriginalMatches(automatic, new StoreUpdateOriginal(true, true, 2)) &&
              !StoreOriginalMatches(absent, new StoreUpdateOriginal(true, false, 0)),
              "original state match");
    }
}
