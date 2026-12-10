using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void TypeOverlaySmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("TYPE_OVERLAY_SMOKE_FAIL: " + scenario);
    }

    private static void CheckTypeOverlayDefinitionCases()
    {
        // The tested production transaction must also be wired into the real catalogue.
        var tweak = SystemInterfaceUiTweaks().Single(x => x.Id == TypeOverlayId);
        TypeOverlaySmokeCheck(tweak.RegistryHive == Microsoft.Win32.RegistryHive.CurrentUser &&
               tweak.RegistryPath == ExplorerAdvanced &&
               tweak.RegistryValueName == TypeOverlayValueName &&
               tweak.RegistryEnabledValue == 0 &&
               !tweak.RequiresAdmin &&
               tweak.RevertAsync != null &&
               tweak.RevertMode == "OriginalRegistryValue" &&
               tweak.RestartRequired, "catalogue wiring");
    }

    private sealed class TypeOverlaySmokeState
    {
        internal int Backups { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool? LastValue { get; set; }
        internal int PriorWrites { get; set; }
        internal int PriorRestores { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<bool, CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static TypeOverlaySmokeState CreateTypeOverlaySmokeState()
    {
        var state = new TypeOverlaySmokeState();
        state.Capture = _ =>
        {
            state.Backups++;
            return Task.CompletedTask;
        };
        state.Apply = (disable, _) =>
        {
            state.LastValue = disable;
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            TypeOverlaySmokeCheck(!ct.IsCancellationRequested, "cancelled restore");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunTypeOverlayMutationCasesAsync(TypeOverlaySmokeState state)
    {
        // 1. ON sets disabled overlay state.
        await ExecuteTypeOverlayMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        TypeOverlaySmokeCheck(state.Backups == 1 && state.Writes == 1 && state.LastValue == true && state.Restores == 0, "ON");

        // 2. OFF sets enabled overlay state, not the captured original.
        await ExecuteTypeOverlayMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        TypeOverlaySmokeCheck(state.Backups == 2 && state.Writes == 2 && state.LastValue == false && state.Restores == 0, "OFF");
    }

    private static async Task RunTypeOverlayFaultCasesAsync(TypeOverlaySmokeState state)
    {
        await RunTypeOverlayFaultCases36Async(state);
        await RunTypeOverlayFaultCases710Async(state);
    }
}

