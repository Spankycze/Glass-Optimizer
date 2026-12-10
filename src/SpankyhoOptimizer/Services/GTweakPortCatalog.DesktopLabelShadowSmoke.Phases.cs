using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void DesktopLabelShadowSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("DESKTOP_SHADOW_TEST_FAILED: " + scenario);
    }

    private sealed class DesktopLabelShadowSmokeState
    {
        internal int Captured { get; set; }
        internal int Writes { get; set; }
        internal int Restored { get; set; }
        internal bool? LastValue { get; set; }
        internal int PriorWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<bool, CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static DesktopLabelShadowSmokeState CreateDesktopLabelShadowSmokeState()
    {
        var state = new DesktopLabelShadowSmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            return Task.CompletedTask;
        };
        state.Write = (s, _) =>
        {
            state.Writes++;
            state.LastValue = s;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            DesktopLabelShadowSmokeCheck(!ct.IsCancellationRequested, "cancelled rollback token");
            state.Restored++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunDesktopLabelShadowMutationCasesAsync(DesktopLabelShadowSmokeState state)
    {
        // 1. Turn on explicitly.
        await ExecuteDesktopLabelShadowMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        DesktopLabelShadowSmokeCheck(state.Captured == 1 && state.Writes == 1 && state.LastValue == true && state.Restored == 0, "enable");

        // 2. Turn off explicitly, rather than restoring an originally-enabled setting.
        await ExecuteDesktopLabelShadowMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        DesktopLabelShadowSmokeCheck(state.Captured == 2 && state.Writes == 2 && state.LastValue == false && state.Restored == 0, "disable");
    }

    private static async Task RunDesktopLabelShadowFaultCasesAsync(DesktopLabelShadowSmokeState state)
    {
        await RunDesktopLabelShadowFaultCases36Async(state);
        await RunDesktopLabelShadowFaultCases710Async(state);
    }
}

