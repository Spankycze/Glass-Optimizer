using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cloud_merge_protection(uint localFlags, byte nowKind,
        int localRollbacks, int localFailures, int remoteRollbacks, int remoteFailures,
        out int rollbacks, out int failures);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cloud_export_item(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, int kindLength,
        int featureSamples, byte managed, byte sleeping, int rollbacks, int verificationSamples,
        [MarshalAs(UnmanagedType.LPWStr)] string? action, int actionLength);

    internal static bool CloudMergeProtection(AiSystemRuntimeItemState? local, AiSystemRuntimeItemState remote,
        DateTime now, out int rollbacks, out int failures)
    {
        rollbacks = failures = 0;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        uint flags = (local is null ? 0u : 1u) | (local?.Managed == true ? 2u : 0u)
            | (local?.Sleeping == true ? 4u : 0u) | (local?.VerificationStartedUtc is not null ? 8u : 0u)
            | (!string.IsNullOrEmpty(local?.PendingMutation) ? 16u : 0u)
            | (local?.OriginalServiceStart is not null ? 32u : 0u)
            | (local?.OriginalTaskEnabled is not null ? 64u : 0u);
        try { return spanky_ai_cloud_merge_protection(flags, (byte)now.Kind, local?.Rollbacks ?? 0,
            local?.FailedBenefitTrials ?? 0, remote.Rollbacks, remote.FailedBenefitTrials, out rollbacks, out failures) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool CloudExportItem(AiSystemRuntimeItemState item)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_cloud_export_item(item.Kind, item.Kind?.Length ?? -1,
            item.FeatureObservationSamples, (byte)(item.Managed ? 1 : 0), (byte)(item.Sleeping ? 1 : 0),
            item.Rollbacks, item.VerificationSamples, item.LastAction, item.LastAction?.Length ?? -1)) == 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JournalEvidence
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Kind;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Mutation;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Phase;
        public int KindLength, MutationLength, PhaseLength, OriginalStart;
        public byte Managed, Sleeping, VerificationPresent;
        public sbyte OriginalTaskEnabled;
    }

    internal enum JournalQuery : uint
    {
        MeasuredTrial, InterruptedOrPending, ActionableRecovery, PendingMutation,
        MaintenanceLease, ManagedKind, OwnedPending, UnownedPending, InterruptedTrial
    }

    private static JournalEvidence JournalState(AiSystemRuntimeItemState state) => new()
    {
        Kind = state.Kind, KindLength = state.Kind?.Length ?? -1,
        Mutation = state.PendingMutation, MutationLength = state.PendingMutation?.Length ?? -1,
        Phase = state.VerificationPhase, PhaseLength = state.VerificationPhase?.Length ?? -1,
        OriginalStart = state.OriginalServiceStart ?? -1,
        Managed = (byte)(state.Managed ? 1 : 0), Sleeping = (byte)(state.Sleeping ? 1 : 0),
        VerificationPresent = (byte)(state.VerificationStartedUtc.HasValue ? 1 : 0),
        OriginalTaskEnabled = state.OriginalTaskEnabled is bool enabled ? (sbyte)(enabled ? 1 : 0) : (sbyte)-1
    };

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trial_time(long start, byte startKind,
        long last, byte lastKind, long now, byte nowKind, int count);

    internal static int MaintenanceTrialTime(DateTime? start, DateTime? last, DateTime now, int count)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return -1;
        try
        {
            return spanky_ai_trial_time(start?.Ticks ?? 0, start.HasValue ? (byte)start.Value.Kind : (byte)255,
                last?.Ticks ?? 0, last.HasValue ? (byte)last.Value.Kind : (byte)255,
                now.Ticks, (byte)now.Kind, count);
        }
        catch (EntryPointNotFoundException) { _available = false; return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trial_service(int status, int currentStart, int original,
        [MarshalAs(UnmanagedType.LPWStr)] string? phase, int phaseLength,
        out int expectedStatus, out int expectedStart);

    internal static int MaintenanceServiceMismatch(int status, int currentStart, int? original,
        string? phase, out int expectedStatus, out int expectedStart)
    {
        expectedStatus = expectedStart = 0;
        if (!IsAvailable || Version < RuntimePolicyAbi) return -1;
        try
        {
            return spanky_ai_trial_service(status, currentStart, original ?? -1, phase,
                phase?.Length ?? -1, out expectedStatus, out expectedStart);
        }
        catch (EntryPointNotFoundException) { _available = false; return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trial_task(byte enabled, byte running,
        [MarshalAs(UnmanagedType.LPWStr)] string? phase, int phaseLength);

    internal static int MaintenanceTaskMismatch(bool enabled, bool running, string? phase)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return -1;
        try { return spanky_ai_trial_task((byte)(enabled ? 1 : 0), (byte)(running ? 1 : 0), phase, phase?.Length ?? -1); }
        catch (EntryPointNotFoundException) { _available = false; return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trial_external_need(
        [MarshalAs(UnmanagedType.LPWStr)] string? phase, int phaseLength, byte active);

    internal static bool MaintenanceExternalNeed(string? phase, bool active)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_trial_external_need(phase, phase?.Length ?? -1, (byte)(active ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trial_restore(int workload, byte gameActive);

    internal static bool MaintenanceTrialRestore(AiWorkloadClass workload, bool gameActive)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_trial_restore((int)workload, (byte)(gameActive ? 1 : 0)) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_schedule_due(long next, byte present, long now);

    internal static bool MaintenanceScheduleDue(DateTime? next, DateTime now)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_schedule_due(next?.Ticks ?? 0,
            (byte)(next.HasValue ? 1 : 0), now.Ticks)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_hold_release(uint mode, ref JournalEvidence state, byte verified,
        long changed, byte changedPresent, long next, byte nextPresent, long now);

    internal static int MaintenanceHoldRelease(uint mode, AiSystemRuntimeItemState state, DateTime now)
    {
        RequireRuntimePolicy();
        var evidence = JournalState(state);
        return RuntimePolicyResult(spanky_ai_hold_release(mode, ref evidence, (byte)(state.PerformanceVerified ? 1 : 0),
            state.LastChangedUtc?.Ticks ?? 0, (byte)(state.LastChangedUtc.HasValue ? 1 : 0),
            state.OriginalTaskNextRunUtc?.Ticks ?? 0, (byte)(state.OriginalTaskNextRunUtc.HasValue ? 1 : 0), now.Ticks));
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_service_wakeup(uint mode, int original, int live);

    internal static int MaintenanceServiceWakeup(uint mode, int? original, int live)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_service_wakeup(mode, original ?? -1, live));
    }

    private static void RequireRuntimePolicy()
    {
        // Unknown ownership must never become an empty journal or authorize a write.
        if (!IsAvailable || Version < RuntimePolicyAbi)
            throw new InvalidOperationException("NativeCore runtime policy unavailable; ownership preserved.");
    }

    // The helper sees only the native verdict, never the argument behind it, so
    // it must not name a parameter its callers own.
    private static int RuntimePolicyResult(int result) => result switch
    {
        >= 0 => result,
        -2 => throw new InvalidOperationException("The owned recovery journal has no item kind."),
        -3 => throw new InvalidOperationException("The task deadline exceeds DateTime.MaxValue."),
        _ => throw new InvalidOperationException("NativeCore rejected runtime evidence; ownership preserved.")
    };

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_journal_query(ref JournalEvidence state, JournalQuery query,
        [MarshalAs(UnmanagedType.LPWStr)] string? filter, int filterLength);

    internal static bool JournalMatches(AiSystemRuntimeItemState state, JournalQuery query, string? kind = null)
    {
        RequireRuntimePolicy();
        var evidence = JournalState(state);
        return RuntimePolicyResult(spanky_ai_journal_query(ref evidence, query, kind, kind?.Length ?? -1)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_journal_order([In] long[] ticks, uint count, [Out] int[] indices);

    internal static IReadOnlyList<AiSystemRuntimeItemState> OrderPendingJournal(List<AiSystemRuntimeItemState> items)
    {
        RequireRuntimePolicy();
        var ticks = new long[items.Count];
        var order = new int[items.Count];
        for (int i = 0; i < items.Count; i++) ticks[i] = items[i].VerificationStartedUtc!.Value.Ticks;
        if (spanky_ai_journal_order(ticks, (uint)ticks.Length, order) != 1)
            throw new InvalidOperationException("NativeCore could not order the recovery journal.");
        var result = new AiSystemRuntimeItemState[items.Count];
        for (int i = 0; i < result.Length; i++) result[i] = items[order[i]];
        return result;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_retain_experiment_lease(byte trial, byte recovery);

    internal static bool RetainExperimentLease(bool trial, bool recovery)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_retain_experiment_lease((byte)(trial ? 1 : 0), (byte)(recovery ? 1 : 0))) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_owned_state(uint mode, int original, int actual,
        [MarshalAs(UnmanagedType.LPWStr)] string? phase, int phaseLength);

    internal static bool OwnedState(uint mode, int original, int actual, string? phase = null)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_owned_state(mode, original, actual, phase, phase?.Length ?? -1)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_expected_mutation(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, int kindLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? mutation, int mutationLength);

    internal static bool ExpectedMutation(string? kind, string? mutation)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_expected_mutation(kind, kind?.Length ?? -1, mutation, mutation?.Length ?? -1)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_create_intent(ref JournalEvidence state, byte reapply);

    internal static int CreateMutationIntent(AiSystemRuntimeItemState state, bool reapply)
    {
        RequireRuntimePolicy();
        var evidence = JournalState(state);
        return RuntimePolicyResult(spanky_ai_create_intent(ref evidence, (byte)(reapply ? 1 : 0)));
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_recovery_state(uint mode, int original, int actual, byte running);

    internal static string RecoveryState(uint mode, int original, int actual, bool running = false)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_recovery_state(mode, original, actual, (byte)(running ? 1 : 0))) switch
        {
            0 => "external", 1 => "unchanged", 2 => "restore",
            _ => throw new InvalidOperationException("NativeCore returned an unknown recovery decision.")
        };
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_mutation_readback(uint mode, int original, int actual, int status);

    internal static int MutationReadback(uint mode, int original, int actual, int status = 0)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_mutation_readback(mode, original, actual, status));
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_task_reapply(byte enabled, byte running, long last, byte lastPresent,
        long next, byte nextPresent, long now);

    internal static int TaskReapply(TaskRuntimeState task, DateTime now)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_task_reapply((byte)(task.Enabled ? 1 : 0), (byte)(task.Running ? 1 : 0),
            task.LastRunUtc?.Ticks ?? 0, (byte)(task.LastRunUtc.HasValue ? 1 : 0),
            task.NextRunUtc?.Ticks ?? 0, (byte)(task.NextRunUtc.HasValue ? 1 : 0), now.Ticks));
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_task_disable_readback(byte enabled, byte running,
        long before, byte beforeKind, long after, byte afterKind);

    internal static int TaskDisableReadback(TaskRuntimeState before, TaskRuntimeState after)
    {
        RequireRuntimePolicy();
        EncodeDateTime(before.LastRunUtc, out long beforeTicks, out byte beforeKind);
        EncodeDateTime(after.LastRunUtc, out long afterTicks, out byte afterKind);
        return RuntimePolicyResult(spanky_ai_task_disable_readback((byte)(after.Enabled ? 1 : 0),
            (byte)(after.Running ? 1 : 0), beforeTicks, beforeKind, afterTicks, afterKind));
    }
}
