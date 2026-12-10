using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckCeipDefinitionCasesPhase(CeipOriginal absent, CeipOriginal missing, CeipOriginal one)
    {
        CeipSmokeCheck(one.KeyExisted && one.ValueExisted && one.Value == 1, "original one");
        CeipOriginal custom = DecodeCeipOriginal(
            EncodeCeipOriginal(new CeipOriginal(true, true, 5)));
        CeipSmokeCheck(custom.Value == 5, "original custom");

        // 7-9. Reject damaged/foreign or logically impossible receipts.
        bool invalid = false;
        try { _ = DecodeCeipOriginal("ceip-original-v1|foreign|1|1|1"); }
        catch (InvalidDataException) { invalid = true; }
        CeipSmokeCheck(invalid, "foreign receipt");
        invalid = false;
        try { _ = DecodeCeipOriginal("ceip-original-v1|gt.privacy.ceip|0|1|1"); }
        catch (InvalidDataException) { invalid = true; }
        CeipSmokeCheck(invalid, "impossible absent key");
        invalid = false;
        try { _ = DecodeCeipOriginal("ceip-original-v1|gt.privacy.ceip|1|1|not-a-dword"); }
        catch (InvalidDataException) { invalid = true; }
        CeipSmokeCheck(invalid, "invalid DWORD");

        // 10. Match must account for existence and exact original value.
        CeipSmokeCheck(CeipStatesMatch(one, new CeipOriginal(true, true, 1)) &&
              !CeipStatesMatch(one, new CeipOriginal(true, true, 0)) &&
              !CeipStatesMatch(absent, missing), "exact baseline");

        // 11. Only a new key with our lone DWORD may be deleted.
        CeipSmokeCheck(CanRemoveOwnedCeipKey(false, false, 0, false, false) &&
              CanRemoveOwnedCeipKey(false, true, 1, false, true) &&
              !CanRemoveOwnedCeipKey(true, true, 1, false, true) &&
              !CanRemoveOwnedCeipKey(false, true, 0, false, false) &&
              !CanRemoveOwnedCeipKey(false, true, 2, false, true) &&
              !CanRemoveOwnedCeipKey(false, true, 1, true, true) &&
              !CanRemoveOwnedCeipKey(false, true, 1, false, false),
              "non-destructive registry cleanup");
    }
}
