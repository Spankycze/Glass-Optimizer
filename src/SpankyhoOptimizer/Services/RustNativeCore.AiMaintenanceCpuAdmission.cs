using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiMaintenanceCpuAdmissionAbi = 0x000D5500;
    private static int _aiMaintenanceCpuAdmissionAbi = -1;

    private static bool AiMaintenanceCpuAdmissionAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiMaintenanceCpuAdmissionAbi < 0)
                _aiMaintenanceCpuAdmissionAbi =
                    Version >= AiMaintenanceCpuAdmissionAbi ? 1 : 0;
            return _aiMaintenanceCpuAdmissionAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_maintenance_cpu_admission(
        int operation, int a, int b, int c, int d, int e);

    private static bool TryAiMaintenanceCpuAdmission(
        int operation, int a, int b, int c, int d, int e, out int result)
    {
        result = -1;
        if (!AiMaintenanceCpuAdmissionAvailable)
            return false;
        try
        {
            result = spanky_ai_maintenance_cpu_admission(operation, a, b, c, d, e);
            return result >= 0;
        }
        catch (EntryPointNotFoundException)
        {
            _aiMaintenanceCpuAdmissionAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiMaintenanceMayAccrueQuietEvidence(
        bool comparable, bool realIdle, bool recoveryPending, out bool allowed)
    {
        if (!TryAiMaintenanceCpuAdmission(
                1, Flag(comparable), Flag(realIdle), Flag(recoveryPending), 0, 0,
                out int result) || result is < 0 or > 1)
        {
            allowed = false;
            return false;
        }
        allowed = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceMayQueueTweaks(
        bool cpuEvidenceAvailable, bool aiEnabled, out bool allowed)
    {
        if (!TryAiMaintenanceCpuAdmission(
                2, Flag(cpuEvidenceAvailable), Flag(aiEnabled), 0, 0, 0,
                out int result) || result is < 0 or > 1)
        {
            allowed = false;
            return false;
        }
        allowed = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceTrialSafetyTrusted(
        bool cpuEvidenceAvailable, bool smoothPresent, bool stateNormal,
        bool smoothGameActive, bool dangerous, out bool trusted)
    {
        if (!TryAiMaintenanceCpuAdmission(
                3, Flag(cpuEvidenceAvailable), Flag(smoothPresent), Flag(stateNormal),
                Flag(smoothGameActive), Flag(dangerous), out int result) ||
            result is < 0 or > 1)
        {
            trusted = false;
            return false;
        }
        trusted = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceMustRestoreTrial(
        bool cpuEvidenceAvailable, AiWorkloadClass workload, bool gameActive,
        bool trustedSafety, bool realIdle, out bool restore)
    {
        if (!TryAiMaintenanceCpuAdmission(
                4, Flag(cpuEvidenceAvailable), (int)workload, Flag(gameActive),
                Flag(trustedSafety), Flag(realIdle), out int result) ||
            result is < 0 or > 1)
        {
            restore = false;
            return false;
        }
        restore = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceRecoveryOnlyWithoutDiscovery(
        bool cpuEvidenceAvailable, bool hadPendingTrial, bool servicesEnabled,
        bool tasksEnabled, bool devicesEnabled, out bool recoveryOnly)
    {
        if (!TryAiMaintenanceCpuAdmission(
                5, Flag(cpuEvidenceAvailable), Flag(hadPendingTrial), Flag(servicesEnabled),
                Flag(tasksEnabled), Flag(devicesEnabled), out int result) ||
            result is < 0 or > 1)
        {
            recoveryOnly = false;
            return false;
        }
        recoveryOnly = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceMayStartOptionalWork(
        bool aiEnabled, bool recoveryPending, out bool allowed)
    {
        if (!TryAiMaintenanceCpuAdmission(
                6, Flag(aiEnabled), Flag(recoveryPending), 0, 0, 0,
                out int result) || result is < 0 or > 1)
        {
            allowed = false;
            return false;
        }
        allowed = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceMayQueueTweaksDuringRecovery(
        bool cpuEvidenceAvailable, bool aiEnabled, bool recoveryPending, out bool allowed)
    {
        if (!TryAiMaintenanceCpuAdmission(
                7, Flag(cpuEvidenceAvailable), Flag(aiEnabled), Flag(recoveryPending), 0, 0,
                out int result) || result is < 0 or > 1)
        {
            allowed = false;
            return false;
        }
        allowed = result == 1;
        return true;
    }

    internal static bool TryAiMaintenanceTickIntervalSeconds(
        int ordinarySeconds, bool cpuEvidenceAvailable, bool pendingTrial,
        bool interruptedRecoveryPending, out int seconds)
    {
        if (!TryAiMaintenanceCpuAdmission(
                8, ordinarySeconds, Flag(cpuEvidenceAvailable), Flag(pendingTrial),
                Flag(interruptedRecoveryPending), 0, out int result) ||
            result is < 5 or > 240)
        {
            seconds = 0;
            return false;
        }
        seconds = result;
        return true;
    }

    private static int Flag(bool value) => value ? 1 : 0;
}
