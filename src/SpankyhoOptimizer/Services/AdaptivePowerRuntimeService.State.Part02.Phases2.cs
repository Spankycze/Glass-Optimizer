using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private RuntimeMode ChooseModePhase(RustNativeCore.PowerModeInput input)
    {
        var state = new RustNativeCore.PowerModeState
        {
            PerformanceVotes = _performanceVotes,
            IdleVotes = _idleVotes,
            ExitVotes = _exitPerformanceVotes,
            ThermalVotes = _thermalGuardVotes,
            DeferredTransitions = _deferredOrdinaryTransitions
        };
        RuntimeMode result = (RuntimeMode)RustNativeCore.ChoosePowerMode(input, ref state);
        _performanceVotes = state.PerformanceVotes;
        _idleVotes = state.IdleVotes;
        _exitPerformanceVotes = state.ExitVotes;
        _thermalGuardVotes = state.ThermalVotes;
        _deferredOrdinaryTransitions = state.DeferredTransitions;
        return result;
    }
}
