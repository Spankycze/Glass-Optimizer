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


}
