using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakFactory
{

    private static void DwordSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "GENERIC_DWORD_SMOKE_FAIL: " + scenario);
    }

    private static void CheckDwordDefinitionCases()
    {
        // 1. Both old public API shapes retain their original metadata.
        TweakDefinition policy = Dword(
            "smoke.policy", "privacy", "Telemetry", "Policy", "Test",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Smoke", "On", 0, null,
            true, true, TweakRisk.Safe, true, "Nízký", null, 19041, "Any", true);
        DwordSmokeCheck(policy.Id == "smoke.policy" && policy.Recommended &&
              policy.RestartRequired && policy.RequiresAdmin &&
              policy.RegistryHive == RegistryHive.LocalMachine &&
              policy.RegistryValueName == "On" &&
              policy.RegistryEnabledValue == 0 &&
              policy.RevertMode == "OriginalRegistryValue" &&
              policy.SetAsync is not null && policy.RevertAsync is not null,
              "legacy overload metadata");

        // 2. The old explicitly-disabled-value signature is still present.
        TweakDefinition appearance = Dword(
            "smoke.appearance", "ui", "Vzhled", "Theme", "Test",
            RegistryHive.CurrentUser, @"Software\Smoke", "Theme", 1, 0,
            false, false, TweakRisk.Optional, false,
            "Nízký", null, 19041, "Any", false);
        DwordSmokeCheck(appearance.Id == "smoke.appearance" && !appearance.RequiresAdmin &&
              appearance.RegistryEnabledValue == 1 && !appearance.Recommended &&
              appearance.RegistryPath == @"Software\Smoke",
              "explicit-disabled-value overload metadata");
    }

    private sealed class DwordSmokeState
    {
        internal int? Current { get; set; } = 1;
        internal int? Original { get; set; }
        internal bool HasOriginal { get; set; }
        internal int CaptureCount { get; set; }
        internal int WriteCount { get; set; }
        internal int RestoreCount { get; set; }
        internal bool Failed { get; set; }
        internal int BeforeWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static DwordSmokeState CreateDwordSmokeState()
    {
        var state = new DwordSmokeState();
        state.Capture = ct =>
        {
            DwordSmokeCheck(!ct.IsCancellationRequested, "capture token");
            state.CaptureCount++;
            if (!state.HasOriginal)
            {
                state.Original = state.Current;
                state.HasOriginal = true;
            }
            return Task.CompletedTask;
        };
        state.Apply = ct =>
        {
            DwordSmokeCheck(!ct.IsCancellationRequested, "apply token");
            state.WriteCount++;
            state.Current = 0;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            DwordSmokeCheck(!ct.IsCancellationRequested, "restore token");
            state.RestoreCount++;
            if (!state.HasOriginal) return Task.FromResult(false);
            state.Current = state.Original;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunDwordMutationCasesAsync(DwordSmokeState state)
    {
        // 3. Ordinary DWORD 1 -> 0 -> 1.
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 0 && state.Original == 1 && state.CaptureCount == 1 &&
              state.WriteCount == 1 && state.RestoreCount == 0, "enable");
        await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 1 && state.Original == 1 && state.CaptureCount == 1 &&
              state.WriteCount == 1 && state.RestoreCount == 1, "restore one");

        // 4. ORIGINAL ALREADY ENABLED: restoration MUST NOT delete DWORD 0.
        state.Current = 0; state.Original = null; state.HasOriginal = false;
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 0 && state.Original == 0, "originally enabled must remain 0");

        // 5. Original absent DWORD restored as absent, not an invented default.
        state.Current = null; state.Original = null; state.HasOriginal = false;
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current is null && state.Original is null, "original absent restored");

        // 6. Custom state.Original 7, not disabledValue fallback 1/0.
        state.Current = 7; state.Original = null; state.HasOriginal = false;
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 7 && state.Original == 7, "custom original restored");

        // 7. Repeated enable cannot replace initial state.Original in the store.
        state.Current = 7; state.Original = null; state.HasOriginal = false;
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteDwordMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 0 && state.Original == 7, "repeat ON first baseline");
        await ExecuteDwordMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.Current == 7, "repeat ON then OFF");

        // 8. OFF never calls state.Capture, regardless of saved state.
        int priorCapture = state.CaptureCount;
        await ExecuteDwordMutationAsync(false,
            _ => throw new IOException("OFF attempted to overwrite the backup"),
            state.Apply, state.Restore, CancellationToken.None);
        DwordSmokeCheck(state.CaptureCount == priorCapture, "OFF cannot recapture original");

        // 9. OFF missing backup refuses to state.Apply guessed disabledValue.
        state.BeforeWrites = state.WriteCount;
        state.Failed = false;
        try
        {
            await ExecuteDwordMutationAsync(false, state.Capture, state.Apply,
                _ => Task.FromResult(false), CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        DwordSmokeCheck(state.Failed && state.WriteCount == state.BeforeWrites, "missing original fails closed");
    }
}

