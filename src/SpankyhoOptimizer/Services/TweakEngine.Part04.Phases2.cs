using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{

    private static void InvalidateDetectionPhase(TweakDefinition tweak, Exception error, int kind)
    {
        if (kind == RustNativeCore.TweakCoreInvalidateUnsupported)
        {
            tweak.Status = "Nepodporováno • " + error.Message;
            tweak.ExecutionState = TweakExecutionState.Unsupported;
            tweak.LastError = null;
            return;
        }
        if (kind == RustNativeCore.TweakCoreInvalidateRequiresElevation)
        {
            tweak.Status = "Vyžaduje oprávnění správce";
            tweak.ExecutionState = TweakExecutionState.RequiresElevation;
            tweak.LastError = error.Message;
            LogService.Error("tweaks", "Detect " + tweak.Id, error);
            return;
        }
        tweak.Status = "Nelze zjistit";
        tweak.ExecutionState = TweakExecutionState.Failed;
        tweak.LastError = error.Message;
        LogService.Error("tweaks", "Detect " + tweak.Id, error);
    }
}
