using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint RepairDiagRulesAbi = 0x000D9200;

    internal const uint RepairFlagGameDvrFseOverride = 1u << 0;
    internal const uint RepairFlagMpoDisabledOverride = 1u << 1;
    internal const uint RepairFlagTdrDelayOverride = 1u << 2;
    internal const uint RepairFlagThumbnailAutorun = 1u << 3;
    internal const uint RepairFlagThumbnailWowAutorun = 1u << 4;
    internal const uint RepairFlagDisablePagingExecutive = 1u << 5;
    internal const uint RepairFlagSystemResponsivenessOverride = 1u << 6;
    internal const uint RepairFlagAutoEndTasks = 1u << 7;
    internal const uint RepairFlagHungAppTimeoutAggressive = 1u << 8;
    internal const uint RepairFlagWaitToKillAppAggressive = 1u << 9;
    internal const uint RepairFlagWaitToKillSvcOverride = 1u << 10;
    internal const uint RepairFlagSvcHostSplitUintMax = 1u << 11;
    internal const uint RepairFlagSvcHostSplitRamSized = 1u << 12;
    internal const uint RepairFlagReservedStorageDisabled = 1u << 13;
    internal const uint RepairFlagWuNoAutoUpdate = 1u << 14;

    internal const int RepairScanStatusClean = 0;
    internal const int RepairScanStatusNeedsRepair = 1;
    internal const int RepairScanStatusUnknown = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RepairBadTweaksInput
    {
        public int GameDvrFseMode;
        public int OverlayTestMode;
        public int EnableOverlay;
        public byte HasTdrDelay;
        public byte AutoEndTasksIsOne;
        public byte HasHungAppTimeout;
        public byte HasWaitToKillAppTimeout;
        public byte HasWaitToKillServiceTimeout;
        public byte HasSvcHostSplitInt;
        public byte Reserved0;
        public byte Reserved1;
        public int ThumbnailAutorun;
        public int ThumbnailWowAutorun;
        public int DisablePagingExecutive;
        public int SystemResponsiveness;
        public int HungAppTimeout;
        public int WaitToKillAppTimeout;
        public int WaitToKillServiceTimeout;
        public int SvcHostSplitRaw;
        public int SvcHostSplitIntValue;
        public int RamKb;
        public int ShippedWithReserves;
        public int NoAutoUpdate;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_repair_eval_bad_tweaks_registry(
        ref RepairBadTweaksInput input,
        out uint outFlags);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_repair_is_critical_maintenance_task(
        string pathPtr,
        int pathLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_repair_classify_scan_status(
        int issueCount,
        int unverifiableCount);

    internal static bool TryRepairEvalBadTweaksRegistry(
        in RepairBadTweaksInput input,
        out uint flags)
    {
        flags = 0;
        if (!IsAvailable || Version < RepairDiagRulesAbi)
            return false;
        try
        {
            RepairBadTweaksInput copy = input;
            return spanky_repair_eval_bad_tweaks_registry(ref copy, out flags) == 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryRepairIsCriticalMaintenanceTask(string? path, out bool isCritical)
    {
        isCritical = false;
        if (!IsAvailable || Version < RepairDiagRulesAbi || path is null)
            return false;
        try
        {
            int verdict = spanky_repair_is_critical_maintenance_task(path, path.Length);
            if (verdict < 0)
                return false;
            isCritical = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryRepairClassifyScanStatus(
        int issueCount,
        int unverifiableCount,
        out int status)
    {
        status = RepairScanStatusUnknown;
        if (!IsAvailable || Version < RepairDiagRulesAbi)
            return false;
        try
        {
            int verdict = spanky_repair_classify_scan_status(issueCount, unverifiableCount);
            if (verdict < 0)
                return false;
            status = verdict;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
