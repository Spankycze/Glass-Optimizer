using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void UarSmokeAssert(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(
            "UAR_SMOKE_FAIL: " + name);
    }

    private static void CheckUarDefinitionCases()
    {
        // 1. Keep all existing user-visible metadata for the single toggle.
        TweakDefinition definition = UarTweak();
        UarSmokeAssert(definition.Id == UarId && definition.Section == "privacy" &&
            definition.Group == "Activity / Usage" && definition.Recommended &&
            definition.Risk == TweakRisk.Safe && definition.RestartRequired &&
            definition.RequiresAdmin && definition.MinWindowsBuild == 19041 &&
            definition.RegistryHive == RegistryHive.LocalMachine &&
            definition.RegistryPath == UarRegistryPath &&
            definition.RegistryValueName == "DisableUAR" &&
            definition.RegistryEnabledValue == 1 &&
            definition.RevertMode == "OriginalRegistryValue" &&
            definition.RevertAsync is not null, "catalog");

        // 2-5. Capture all possible first-activation key/value shapes.
        UarOriginal missingKey = DecodeUarOriginal(
            EncodeUarOriginal(new UarOriginal(false, false, 0)));
        UarSmokeAssert(!missingKey.KeyExisted && !missingKey.ValueExisted, "absent key");
        UarOriginal missingValue = DecodeUarOriginal(
            EncodeUarOriginal(new UarOriginal(true, false, 0)));
        UarSmokeAssert(missingValue.KeyExisted && !missingValue.ValueExisted, "absent DWORD");
        UarOriginal initialZero = DecodeUarOriginal(
            EncodeUarOriginal(new UarOriginal(true, true, 0)));
        UarSmokeAssert(initialZero.ValueExisted && initialZero.Value == 0, "initial zero");
        UarOriginal initialSeven = DecodeUarOriginal(
            EncodeUarOriginal(new UarOriginal(true, true, 7)));
        CheckUarDefinitionCasesPhase(missingKey, missingValue, initialZero, initialSeven);
    }

    private sealed class UarSmokeState
    {
        internal int? Value { get; set; } = 0;
        internal int? First { get; set; }
        internal bool Saved { get; set; }
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool Failed { get; set; }
        internal int BeforeWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static UarSmokeState CreateUarSmokeState()
    {
        var state = new UarSmokeState();
        state.Capture = ct =>
        {
            UarSmokeAssert(!ct.IsCancellationRequested, "capture token");
            state.Captures++;
            if (!state.Saved) { state.First = state.Value; state.Saved = true; }
            return Task.CompletedTask;
        };
        state.Apply = ct =>
        {
            UarSmokeAssert(!ct.IsCancellationRequested, "write token");
            state.Writes++;
            state.Value = 1;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            UarSmokeAssert(!ct.IsCancellationRequested, "uncancelled restore");
            state.Restores++;
            if (!state.Saved) throw new InvalidOperationException("No saved original");
            state.Value = state.First;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunUarMutationCasesAsync(UarSmokeState state)
    {
        // 12-13. The original zero returns exactly after enable/disable.
        await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value == 1 && state.First == 0 && state.Captures == 1 &&
            state.Writes == 1 && state.Restores == 0, "enable DWORD 1");
        await ExecuteUarMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value == 0 && state.Captures == 1 &&
            state.Writes == 1 && state.Restores == 1, "restore original zero");

        // 14. Absent original state.Value is removed, not replaced with a default.
        state.Value = null; state.First = null; state.Saved = false;
        await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteUarMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value is null && state.First is null, "restore missing original");

        // 15. A nonstandard original state.Value must not be replaced by zero.
        state.Value = 7; state.First = null; state.Saved = false;
        await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteUarMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value == 7 && state.First == 7, "restore custom original");

        // 16. Repeated ON cannot overwrite the state.First captured baseline.
        state.Value = 0; state.First = null; state.Saved = false;
        await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteUarMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value == 1 && state.First == 0, "repeat ON baseline");
        await ExecuteUarMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        UarSmokeAssert(state.Value == 0, "repeat ON restored");
    }
}
