using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ServiceStartSmokeCheck(bool ok, string name)
    {
        if (!ok)
            throw new InvalidOperationException("SERVICE_START_SMOKE_FAIL: " + name);
    }

    private static void CheckServiceStartDefinitionCases()
    {
        const string name = "DPS";
        var definition = ServiceDisableTweak(name, "Diagnostic Policy Service", TweakRisk.Advanced);
        // 1. Same public service tweak ID, manual activation and explicit restore.
        ServiceStartSmokeCheck(definition.Id == "gt.svc.DPS" && definition.Section == "components" &&
              !definition.Recommended && definition.RequiresAdmin &&
              definition.RestartRequired && definition.RevertAsync is not null &&
              definition.RevertMode == "Explicit", "catalog metadata");

        // 2. Original startup types survive a durable receipt round-trip.
        ServiceStartSmokeCheck(ParseServiceStartReceipt(EncodeServiceStartReceipt(name, 2), name) == 2 &&
              ParseServiceStartReceipt(EncodeServiceStartReceipt(name, 3), name) == 3 &&
              ParseServiceStartReceipt(EncodeServiceStartReceipt(name, 4), name) == 4,
              "original types retained");

        // 3. Foreign or malformed receipts and boot drivers fail closed.
        bool invalid = false;
        try { _ = ParseServiceStartReceipt("service-start-original-v1|OtherSvc|2", name); }
        catch (InvalidDataException) { invalid = true; }
        ServiceStartSmokeCheck(invalid, "foreign receipt rejected");
        invalid = false;
        try { _ = ParseServiceStartReceipt("service-start-original-v1|DPS|0", name); }
        catch (InvalidDataException) { invalid = true; }
        ServiceStartSmokeCheck(invalid, "boot driver receipt rejected");
    }

    private sealed class ServiceStartSmokeState
    {
        internal string Name { get; set; } = "DPS";
        internal int? Current { get; set; }
        internal int? Saved { get; set; }
        internal int CaptureCount { get; set; }
        internal int ChangeCount { get; set; }
        internal int SafetyCount { get; set; }
        internal int EarlierChanges { get; set; }
        internal int EarlierCaptures { get; set; }
        internal Func<CancellationToken, Task<int?>> Read { get; set; } = null!;
        internal Func<int, CancellationToken, Task<int>> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task<int>> Load { get; set; } = null!;
        internal Func<int, CancellationToken, Task> Change { get; set; } = null!;
        internal Func<CancellationToken, Task> Safety { get; set; } = null!;
    }

    private static ServiceStartSmokeState CreateServiceStartSmokeState()
    {
        var state = new ServiceStartSmokeState { Current = 2 };
        state.Read = token =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(state.Current);
        };
        state.Capture = (observed, token) =>
        {
            token.ThrowIfCancellationRequested();
            state.CaptureCount++;
            state.Saved ??= observed;
            return Task.FromResult(state.Saved.Value);
        };
        state.Load = token =>
        {
            token.ThrowIfCancellationRequested();
            return state.Saved is int original
                ? Task.FromResult(original)
                : Task.FromException<int>(new InvalidOperationException("No durable receipt"));
        };
        state.Change = (desired, token) =>
        {
            token.ThrowIfCancellationRequested();
            state.ChangeCount++;
            state.Current = desired;
            return Task.CompletedTask;
        };
        state.Safety = token =>
        {
            token.ThrowIfCancellationRequested();
            state.SafetyCount++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunServiceStartMutationCasesAsync(ServiceStartSmokeState state)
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

