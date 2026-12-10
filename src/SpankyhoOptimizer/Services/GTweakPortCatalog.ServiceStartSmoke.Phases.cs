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
        await RunServiceStartMutationCases49Async(state);
        await RunServiceStartMutationCases1013Async(state);
    }
}

