using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckExeWarningsDefinitionCasesPhase()
    {
        var cu = DecodeExeWarningsReceipt(EncodeExeWarningsReceipt(false, true));
        ExeWarningsSmokeCheck(!cu.LmExisted && cu.CuExisted, "only CU existed");

        // 7-8. Malformed/foreign receipts must not be silently accepted.
        bool invalidReceipt = false;
        try { _ = DecodeExeWarningsReceipt("exe-launch-warnings-v1|wrong|1|0"); }
        catch (InvalidDataException) { invalidReceipt = true; }
        ExeWarningsSmokeCheck(invalidReceipt, "foreign receipt");
        invalidReceipt = false;
        try { _ = DecodeExeWarningsReceipt("exe-launch-warnings-v1|gt.sys.exelaunchwarnings|1|2"); }
        catch (InvalidDataException) { invalidReceipt = true; }
        ExeWarningsSmokeCheck(invalidReceipt, "malformed receipt");

        // 9. Both DWORD targets must agree for enabled state detection.
        ExeWarningsSmokeCheck(IsExeWarningPolicyActive(true, true) &&
              !IsExeWarningPolicyActive(true, false) &&
              !IsExeWarningPolicyActive(false, true) &&
              !IsExeWarningPolicyActive(false, false), "two target detection");

        // 10. Only app-owned key with exactly the expected DWORD can be
        // removed. Even an empty new key may be owned by another program.
        ExeWarningsSmokeCheck(CanDeleteExeWarningsCreatedKey(false, false, 0, false, false) &&
              CanDeleteExeWarningsCreatedKey(false, true, 1, false, true) &&
              !CanDeleteExeWarningsCreatedKey(true, true, 1, false, true) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 0, false, false) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 1, false, false) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 2, false, true) &&
              !CanDeleteExeWarningsCreatedKey(false, true, 1, true, true),
              "non-destructive key ownership");
    }
}
