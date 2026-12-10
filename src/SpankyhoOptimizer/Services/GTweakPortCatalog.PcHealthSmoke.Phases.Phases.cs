using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckPcHealthDefinitionCasesPhase(PcHealthOriginal missing, PcHealthOriginal noValue, PcHealthOriginal zero)
    {
        PcHealthSmokeCheck(zero.KeyExisted && zero.ValueExisted && zero.Value == 0, "original DWORD 0");
        PcHealthOriginal other = DecodePcHealthOriginal(
            EncodePcHealthOriginal(new PcHealthOriginal(true, true, 3)));
        PcHealthSmokeCheck(other.Value == 3, "original DWORD 3");

        // 7-9. Tampered/foreign/impossible receipts never pass validation.
        bool rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|foreign|1|1|0"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "foreign receipt");
        rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|gt.sys.pchealth|0|1|0"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "impossible key/value state");
        rejected = false;
        try { _ = DecodePcHealthOriginal("pchealth-original-v1|gt.sys.pchealth|1|1|xyz"); }
        catch (InvalidDataException) { rejected = true; }
        PcHealthSmokeCheck(rejected, "malformed DWORD");

        // 10. Equality must include key/value existence and the exact data.
        PcHealthSmokeCheck(PcHealthMatches(zero, new PcHealthOriginal(true, true, 0)) &&
              !PcHealthMatches(zero, new PcHealthOriginal(true, true, 1)) &&
              !PcHealthMatches(missing, noValue), "state equality");

        // 11. Refuse deleting originally-existing, populated, or edited keys.
        PcHealthSmokeCheck(CanRemoveOwnedPcHealthKey(false, false, 0, false, false) &&
              CanRemoveOwnedPcHealthKey(false, true, 1, false, true) &&
              !CanRemoveOwnedPcHealthKey(true, true, 1, false, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 0, false, false) &&
              !CanRemoveOwnedPcHealthKey(false, true, 2, false, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 1, true, true) &&
              !CanRemoveOwnedPcHealthKey(false, true, 1, false, false),
              "safe key ownership");
    }
}
