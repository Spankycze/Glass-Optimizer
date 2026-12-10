using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckUarDefinitionCasesPhase(UarOriginal missingKey, UarOriginal missingValue, UarOriginal initialZero, UarOriginal initialSeven)
    {
        UarSmokeAssert(initialSeven.ValueExisted && initialSeven.Value == 7, "initial custom");

        // 6-9. Invalid foreign, impossible and damaged receipts are rejected.
        bool bad = false;
        try { _ = DecodeUarOriginal("uar-original-v1|other|1|1|0"); }
        catch (InvalidDataException) { bad = true; }
        UarSmokeAssert(bad, "foreign receipt");
        bad = false;
        try { _ = DecodeUarOriginal("uar-original-v1|gt.privacy.uar|0|1|0"); }
        catch (InvalidDataException) { bad = true; }
        UarSmokeAssert(bad, "impossible receipt");
        bad = false;
        try { _ = DecodeUarOriginal("uar-original-v1|gt.privacy.uar|1|1|bad"); }
        catch (InvalidDataException) { bad = true; }
        UarSmokeAssert(bad, "bad DWORD");
        bad = false;
        try { _ = EncodeUarOriginal(new UarOriginal(false, true, 0)); }
        catch (InvalidDataException) { bad = true; }
        UarSmokeAssert(bad, "impossible snapshot");

        // 10. Key absence, value absence and original DWORD are distinct.
        UarSmokeAssert(UarMatches(initialZero, new UarOriginal(true, true, 0)) &&
            !UarMatches(initialZero, new UarOriginal(true, true, 1)) &&
            !UarMatches(missingKey, missingValue), "exact state matching");

        // 11. Never delete keys with foreign values/subkeys or an original key.
        UarSmokeAssert(CanRemoveUarOwnedKey(false, false, 0, false, false) &&
            CanRemoveUarOwnedKey(false, true, 1, false, true) &&
            !CanRemoveUarOwnedKey(true, true, 1, false, true) &&
            !CanRemoveUarOwnedKey(false, true, 0, false, false) &&
            !CanRemoveUarOwnedKey(false, true, 2, false, true) &&
            !CanRemoveUarOwnedKey(false, true, 1, true, true) &&
            !CanRemoveUarOwnedKey(false, true, 1, false, false),
            "nonrecursive owned deletion guard");
    }
}
