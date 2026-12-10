using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CeipSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "CEIP_MUTATION_SMOKE_FAIL: " + scenario);
    }

    private static void CheckCeipDefinitionCases()
    {
        // 1. Preserve the original public catalogue contract.
        TweakDefinition tweak = CeipTweak();
        CeipSmokeCheck(tweak.Id == CeipId && tweak.Section == "privacy" &&
              tweak.Group == "Telemetry" && tweak.Recommended &&
              tweak.Risk == TweakRisk.Safe && tweak.RestartRequired &&
              tweak.RequiresAdmin && tweak.RegistryHive == RegistryHive.LocalMachine &&
              tweak.RegistryPath == CeipRegistryPath &&
              tweak.RegistryValueName == CeipValueName &&
              tweak.RegistryEnabledValue == 0 &&
              tweak.RevertAsync is not null &&
              tweak.RevertMode == "OriginalRegistryValue", "catalog");

        // 2. Never reuse a legacy generic DWORD snapshot.
        CeipSmokeCheck(CeipBackupId == "gt.privacy.ceip.original-v1" &&
              CeipBackupId != CeipId, "versioned original");

        // 3-6. Durably distinguish both types of absence and prior values.
        CeipOriginal absent = DecodeCeipOriginal(
            EncodeCeipOriginal(new CeipOriginal(false, false, 0)));
        CeipSmokeCheck(!absent.KeyExisted && !absent.ValueExisted, "key absent");
        CeipOriginal missing = DecodeCeipOriginal(
            EncodeCeipOriginal(new CeipOriginal(true, false, 0)));
        CeipSmokeCheck(missing.KeyExisted && !missing.ValueExisted, "value absent");
        CeipOriginal one = DecodeCeipOriginal(
            EncodeCeipOriginal(new CeipOriginal(true, true, 1)));
        CheckCeipDefinitionCasesPhase(absent, missing, one);
    }

    private sealed class CeipSmokeState
    {
        internal int? Current { get; set; } = 1;
        internal int? Original { get; set; }
        internal bool Saved { get; set; }
        internal int Saves { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool Failed { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Save { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static CeipSmokeState CreateCeipSmokeState()
    {
        var state = new CeipSmokeState();
        state.Save = ct =>
        {
            CeipSmokeCheck(!ct.IsCancellationRequested, "save token");
            state.Saves++;
            if (!state.Saved) { state.Original = state.Current; state.Saved = true; }
            return Task.CompletedTask;
        };
        state.Apply = ct =>
        {
            CeipSmokeCheck(!ct.IsCancellationRequested, "write token");
            state.Writes++;
            state.Current = 0;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            CeipSmokeCheck(!ct.IsCancellationRequested, "restore token");
            state.Restores++;
            if (!state.Saved)
                throw new InvalidOperationException("original backup is missing");
            state.Current = state.Original;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunCeipMutationCasesAsync(CeipSmokeState state)
    {
        // 12-13. An existing CEIPEnable 1 -> 0 -> precisely 1.
        await ExecuteCeipMutationAsync(true, state.Save, state.Apply, state.Restore, CancellationToken.None);
        CeipSmokeCheck(state.Current == 0 && state.Original == 1 && state.Saves == 1 &&
              state.Writes == 1 && state.Restores == 0, "CEIP OFF");
        await ExecuteCeipMutationAsync(false, state.Save, state.Apply, state.Restore, CancellationToken.None);
        CeipSmokeCheck(state.Current == 1 && state.Saves == 1 && state.Writes == 1 && state.Restores == 1,
              "CEIP original restored");

        // 14. Restore a truly absent value instead of introducing DWORD 1.
        state.Current = null; state.Original = null; state.Saved = false;
        await ExecuteCeipMutationAsync(true, state.Save, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteCeipMutationAsync(false, state.Save, state.Apply, state.Restore, CancellationToken.None);
        CeipSmokeCheck(state.Current is null && state.Original is null, "originally missing policy restored");

        // 15. Repeated ON must preserve the first state.Original state.
        state.Current = 5; state.Original = null; state.Saved = false;
        await ExecuteCeipMutationAsync(true, state.Save, state.Apply, state.Restore, CancellationToken.None);
        await ExecuteCeipMutationAsync(true, state.Save, state.Apply, state.Restore, CancellationToken.None);
        CeipSmokeCheck(state.Current == 0 && state.Original == 5, "repeated ON retains original");
        await ExecuteCeipMutationAsync(false, state.Save, state.Apply, state.Restore, CancellationToken.None);
        CeipSmokeCheck(state.Current == 5, "repeated ON restores original 5");
    }
}
