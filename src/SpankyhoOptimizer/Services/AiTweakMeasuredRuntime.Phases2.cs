using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    private static void ValidatePerformanceStatePhase(PerformanceState state)
    {
        if (state.History is null || state.LastEvidence is null ||
            state.History.Any(h => h is null ||
                string.IsNullOrWhiteSpace(h.Id) ||
                h.Baseline is null || h.Candidate is null || h.Reference is null))
            throw new InvalidDataException("AI measured performance history has invalid required fields.");

        if (state.Trial is not { } trial) return;
        bool phaseValid = RustNativeCore.TryValidateAiTweakTrialPhase(trial.Phase, out bool nativePhaseValid)
            ? nativePhaseValid
            : trial.Phase is ("Baseline A" or "Applying B" or
                              "Candidate B" or "Reference A" or
                              "Accepting B" or "Recovery");
        if (string.IsNullOrWhiteSpace(trial.Id) ||
            trial.StartedUtc == default ||
            trial.Baseline is null || trial.Candidate is null || trial.Reference is null ||
            !phaseValid)
            throw new InvalidDataException("AI measured trial has invalid phase or required fields.");
    }
}
