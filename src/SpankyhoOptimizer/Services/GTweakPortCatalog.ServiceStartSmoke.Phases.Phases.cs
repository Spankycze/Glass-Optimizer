using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunServiceStartMutationCases49Async(ServiceStartSmokeState state)
    {
        // 4. Automatic (2) -> Disabled (4) saves original and changes type.
        await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.Current == 4 && state.Saved == 2 && state.ChangeCount == 1 &&
              state.CaptureCount == 1 && state.SafetyCount == 1, "disable Automatic");

        // 5. Repeated ON is idempotent and cannot overwrite saved Automatic.
        await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.Current == 4 && state.Saved == 2 && state.ChangeCount == 1 && state.CaptureCount == 2,
            "repeat ON preserves original");

        // 6. OFF restores original Automatic, not a hardcoded Manual.
        await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.Current == 2 && state.Saved == 2 && state.ChangeCount == 2, "restore Automatic");

        // 7. Repeated OFF does not write again.
        await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.ChangeCount == 2 && state.Current == 2, "repeat OFF idempotent");

        // 8. Original Manual (3) -> Disabled -> Manual roundtrip.
        state.Current = 3; state.Saved = null;
        await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.Current == 3 && state.Saved == 3, "restore Manual");

        // 9. Already-disabled service is never enabled on OFF.
        state.Current = 4; state.Saved = null;
        state.EarlierChanges = state.ChangeCount;
        await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change, state.Safety,
            CancellationToken.None);
        ServiceStartSmokeCheck(state.Current == 4 && state.Saved == 4 && state.ChangeCount == state.EarlierChanges,
            "originally disabled remains disabled");
    }

    private static async Task RunServiceStartMutationCases1013Async(ServiceStartSmokeState state)
    {
        // 10. Missing backup on OFF never writes Manual or anything else.
        state.Saved = null; state.Current = 4;
        bool missing = false;
        state.EarlierChanges = state.ChangeCount;
        try
        {
            await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, CancellationToken.None);
        }
        catch (InvalidOperationException) { missing = true; }
        ServiceStartSmokeCheck(missing && state.ChangeCount == state.EarlierChanges && state.Current == 4,
            "missing original fails closed");

        // 11. Service safety refusal occurs BEFORE backup and any SCM writes.
        state.Current = 2; state.Saved = null;
        state.EarlierCaptures = state.CaptureCount;
        bool blocked = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change,
                _ => throw new InvalidOperationException("Critical service blocked"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { blocked = true; }
        ServiceStartSmokeCheck(blocked && state.CaptureCount == state.EarlierCaptures &&
              state.ChangeCount == state.EarlierChanges && state.Current == 2, "critical service blocked");

        // 12. Persisting the original fails closed before the first SCM write.
        bool backupFault = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read,
                (_, _) => throw new IOException("Receipt not durable"), state.Load, state.Change, state.Safety,
                CancellationToken.None);
        }
        catch (IOException) { backupFault = true; }
        ServiceStartSmokeCheck(backupFault && state.Current == 2 && state.ChangeCount == state.EarlierChanges,
            "receipt persistence fail closed");

        // 13. Existing receipt and third-party modification must not be overwritten.
        state.Saved = 2; state.Current = 3;
        bool thirdParty = false;
        try
        {
            await ExecuteServiceStartMutationAsync(true, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, CancellationToken.None);
        }
        catch (InvalidOperationException) { thirdParty = true; }
        ServiceStartSmokeCheck(thirdParty && state.Current == 3 && state.ChangeCount == state.EarlierChanges,
            "third-party change blocks ON");
        // OFF also refuses to override a third-party Manual start type.
        thirdParty = false;
        try
        {
            await ExecuteServiceStartMutationAsync(false, state.Name, state.Read, state.Capture, state.Load, state.Change,
                state.Safety, CancellationToken.None);
        }
        catch (InvalidOperationException) { thirdParty = true; }
        ServiceStartSmokeCheck(thirdParty && state.Current == 3 && state.ChangeCount == state.EarlierChanges,
            "third-party change blocks OFF");
    }
}

