using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void LockScreenTimeoutSmokeCheck(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(
            "LOCK_SCREEN_TIMEOUT_SMOKE_FAIL: " + label);
    }

    private static void CheckLockScreenDefinitionCase()
    {
        TweakDefinition tweak = LockScreenTimeoutTweak();
        LockScreenTimeoutSmokeCheck(tweak.Id == LockScreenTimeoutId &&
              tweak.Section == "system" && tweak.Group == "Napájení" &&
              tweak.Risk == TweakRisk.Optional &&
              !tweak.Recommended && !tweak.RestartRequired &&
              tweak.RequiresAdmin && tweak.RevertAsync is not null &&
              tweak.RevertMode == "OriginalRegistryValue" &&
              tweak.RegistryHive == RegistryHive.LocalMachine &&
              tweak.RegistryPath == LockScreenTimeoutKey &&
              tweak.RegistryValueName == "Attributes" &&
              tweak.RegistryEnabledValue == 2, "catalog contract");

    }

    private sealed class LockScreenTimeoutSmokeState
    {
        internal int? Original { get; set; }
        internal int? Current { get; set; } = 1;
        internal bool BackedUp { get; set; }
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool Threw { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static LockScreenTimeoutSmokeState CreateLockScreenTimeoutSmokeState()
    {
        var state = new LockScreenTimeoutSmokeState();
        state.Capture = token =>
        {
            LockScreenTimeoutSmokeCheck(!token.IsCancellationRequested, "capture cancellation");
            state.Captures++;
            if (!state.BackedUp)
            {
                state.Original = state.Current;
                state.BackedUp = true;
            }
            return Task.CompletedTask;
        };
        state.Apply = token =>
        {
            LockScreenTimeoutSmokeCheck(!token.IsCancellationRequested, "write cancellation");
            state.Writes++;
            state.Current = 2;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            LockScreenTimeoutSmokeCheck(!token.IsCancellationRequested, "restore cancellation");
            state.Restores++;
            if (!state.BackedUp) return Task.FromResult(false);
            state.Current = state.Original;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunLockMutationCasesAsync(LockScreenTimeoutSmokeState state)
    {
        // 2-3: Attributes 1 -> 2 -> 1; OFF doesn't recapture or set hardcoded 1.
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current == 2 && state.Original == 1 && state.Captures == 1 &&
              state.Writes == 1 && state.Restores == 0, "expose setting");
        await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current == 1 && state.Captures == 1 && state.Writes == 1 && state.Restores == 1,
            "restore original 1");

        // 4: An state.Original 0 remains 0, not a synthetic default.
        state.Current = 0; state.BackedUp = false; state.Original = null;
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current == 0 && state.Original == 0, "preserve original 0");

        // 5: An state.Original already set to 2 stays 2 on OFF.
        state.Current = 2; state.BackedUp = false; state.Original = null;
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current == 2 && state.Original == 2, "originally exposed remains exposed");

        // 6: An absent Attributes value stays absent on OFF.
        state.Current = null; state.BackedUp = false; state.Original = null;
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current is null && state.Original is null, "restore originally absent value");

        // 7: Repeated ON doesn't replace the first state.Original.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteLockScreenTimeoutMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Original == 1 && state.Current == 2, "first original preserved");
        await ExecuteLockScreenTimeoutMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        LockScreenTimeoutSmokeCheck(state.Current == 1, "repeat original restoration");
    }
}

