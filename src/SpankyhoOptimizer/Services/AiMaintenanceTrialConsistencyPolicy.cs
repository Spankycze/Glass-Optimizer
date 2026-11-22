using System;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Checks actual phase readback before any next A/B/A performance sample.
/// External state change invalidates attribution and gives Windows/user
/// control back; it must not be counted as measured no-benefit.
/// </summary>
internal static class AiMaintenanceTrialConsistencyPolicy
{
    internal static bool MustRestoreForWorkload(AiWorkloadClass workload, bool gameActive) =>
        RustNativeCore.MaintenanceTrialRestore(workload, gameActive);

    internal static string? ServiceMismatch(
        ServiceControllerStatus status, int currentStart,
        int? originalStart, string? phase) =>
        RustNativeCore.MaintenanceServiceMismatch((int)status, currentStart, originalStart, phase,
            out int expectedStatus, out int expectedStart) switch
        {
            0 => null,
            1 => "invalid A/B/A service phase",
            2 => "original service start mode missing or unsafe",
            3 => $"service was externally changed from expected {(ServiceControllerStatus)expectedStatus} to {status}",
            4 => $"service start type externally changed (expected {expectedStart}, found {currentStart})",
            _ => "NativeCore trial evidence unavailable"
        };

    internal static string? TaskMismatch(TaskRuntimeState task, string? phase) =>
        RustNativeCore.MaintenanceTaskMismatch(task.Enabled, task.Running, phase) switch
        {
            0 => null,
            1 => "invalid A/B/A task phase",
            2 => "task enable state changed outside AI",
            3 => "task is running during reference A; measurement is not comparable",
            4 => "task started during Candidate B",
            _ => "NativeCore trial evidence unavailable"
        };

    internal static bool IsExternalNeed(string? phase, bool active) =>
        RustNativeCore.MaintenanceExternalNeed(phase, active);

    internal static string RunFunctionalSmoke()
    {
        var now = new DateTime(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);
        var task = new TaskRuntimeState(true, false, now.AddHours(4), now.AddHours(-4));
        if (ServiceMismatch(ServiceControllerStatus.Stopped, 3, 2, "CandidateB") != null ||
            ServiceMismatch(ServiceControllerStatus.Running, 2, 2, "ReferenceA") != null ||
            ServiceMismatch(ServiceControllerStatus.Running, 3, 2, "CandidateB") == null ||
            ServiceMismatch(ServiceControllerStatus.Stopped, 2, 2, "CandidateB") == null ||
            ServiceMismatch(ServiceControllerStatus.Stopped, 2, 2, "ReferenceA") == null ||
            ServiceMismatch(ServiceControllerStatus.Running, 3, 2, "ReferenceA") == null ||
            TaskMismatch(task with { Enabled = false }, "CandidateB") != null ||
            TaskMismatch(task, "ReferenceA") != null ||
            TaskMismatch(task, "CandidateB") == null ||
            TaskMismatch(task with { Enabled = false, Running = true }, "CandidateB") == null ||
            !MustRestoreForWorkload(AiWorkloadClass.Interactive, false) ||
            !MustRestoreForWorkload(AiWorkloadClass.Game, false) ||
            !MustRestoreForWorkload(AiWorkloadClass.Idle, true) ||
            MustRestoreForWorkload(AiWorkloadClass.Background, false) ||
            !MustRestoreForWorkload(AiWorkloadClass.Unknown, false) ||
            ServiceMismatch(ServiceControllerStatus.Stopped, 3, 2, null) == null ||
            ServiceMismatch(ServiceControllerStatus.Stopped, 3, 2, "Unknown") == null ||
            TaskMismatch(task with { Enabled = false }, null) == null ||
            TaskMismatch(task with { Enabled = false }, "Unknown") == null ||
            !IsExternalNeed("CandidateB", true) ||
            IsExternalNeed("ReferenceA", true) ||
            IsExternalNeed("CandidateB", false) ||
            IsExternalNeed(null, true) ||
            IsExternalNeed("Unknown", true))
            throw new InvalidOperationException(
                "AI A/B/A phase consistency or interactive-workload restoration regressed.");
        return "AI_ABA_PHASE_CONSISTENCY_SMOKE_OK service=4 task=4 " +
            "interactiveRestore=true backgroundPreserved=true externalNeedAttribution=true readOnly=true writes=0";
    }
}