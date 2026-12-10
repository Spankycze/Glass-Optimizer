using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private static byte[] EncodeStartupLocator(StartupEntry entry)
    {
        using var ms = new MemoryStream(128);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.Hive);
        ms.Write(lenBuf);
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.View);
        ms.Write(lenBuf);
        WriteOptUtf8(ms, entry.Id, lenBuf);
        WriteOptUtf8(ms, entry.Name, lenBuf);
        WriteOptUtf8(ms, entry.RunPath, lenBuf);
        WriteOptUtf8(ms, entry.SourceKind, lenBuf);
        WriteOptUtf8(ms, entry.SourceId, lenBuf);
        return ms.ToArray();
    }

    private static void WriteOptUtf8(MemoryStream ms, string? value, Span<byte> lenBuf)
    {
        if (value is null)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, uint.MaxValue);
            ms.Write(lenBuf);
            return;
        }
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)bytes.Length);
        ms.Write(lenBuf);
        ms.Write(bytes);
    }

    internal static bool TrySameBgStartupLocator(StartupEntry expected, StartupEntry current, out bool same)
    {
        same = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            byte[] expBytes = EncodeStartupLocator(expected);
            byte[] curBytes = EncodeStartupLocator(current);
            int verdict = spanky_ai_ops_bg_same_startup_locator(
                expBytes, (nuint)expBytes.Length, curBytes, (nuint)curBytes.Length);
            if (verdict is not (0 or 1))
                return false;
            same = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinMonotonicInterval(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_monotonic_interval(
                lastStamp, nowStamp, frequency, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryShouldRunMonotonicDeepScan(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool shouldRun,
        out long newStamp)
    {
        shouldRun = false;
        newStamp = lastStamp;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_should_run_monotonic_deep_scan(
                lastStamp, nowStamp, frequency, interval.Ticks, out newStamp);
            if (verdict is not (0 or 1))
                return false;
            shouldRun = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinRecentInterval(
        DateTime lastUtc,
        DateTime nowUtc,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_recent_interval(
                lastUtc.Ticks, nowUtc.Ticks, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyAiOpsItemKind(string? kind, out int kindCode)
    {
        kindCode = AiOpsItemKindUnknown;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_classify_item_kind(kind);
            if (verdict is < 0 or > 3)
                return false;
            kindCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyDriverDisposition(
        in AiDriverDispositionInputNative input,
        out int disposition)
    {
        disposition = DriverDispObserve;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_classify_driver_disposition(in input);
            if (verdict is < 0 or > DriverDispBlockAttachedActive)
                return false;
            disposition = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsServiceBaselineStable(double baselineLoad, out bool stable)
    {
        stable = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_baseline_stable(baselineLoad);
            if (verdict is not (0 or 1))
                return false;
            stable = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateServicePreControllerGate(
        bool managed,
        bool sleeping,
        bool statusRunning,
        bool quietEnough,
        bool windowsOwned,
        out int gateCode)
    {
        gateCode = SvcPreProceed;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_pre_controller_gate(
                (byte)(managed ? 1 : 0),
                (byte)(sleeping ? 1 : 0),
                (byte)(statusRunning ? 1 : 0),
                (byte)(quietEnough ? 1 : 0),
                (byte)(windowsOwned ? 1 : 0));
            if (verdict is < 0 or > SvcPreBlockUntrustedUnowned)
                return false;
            gateCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateServicePostControllerGate(
        in AiServicePostControllerInputNative input,
        out int gateCode)
    {
        gateCode = SvcPostObserve;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_service_post_controller_gate(in input);
            if (verdict is < 0 or > SvcPostBlockRunningDependents)
                return false;
            gateCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanTaskScheduleRestore(
        bool originalTaskEnabledTrue,
        bool currentEnabled,
        bool isReferenceA,
        out int planCode)
    {
        planCode = TaskRestoreRejectMissingOriginal;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_task_schedule_restore(
                (byte)(originalTaskEnabledTrue ? 1 : 0),
                (byte)(currentEnabled ? 1 : 0),
                (byte)(isReferenceA ? 1 : 0));
            if (verdict is < 0 or > TaskRestoreAlreadyEnabledRelinquish)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanInterruptedRecovery(
        in AiInterruptedRecoveryInputNative input,
        out int planCode)
    {
        planCode = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_interrupted_recovery(in input);
            if (verdict is < RecoverPreserveUnownedPending or > RecoverSvcRestoreTrial)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanServiceRestoreWrites(
        int? originalStart,
        int liveStart,
        bool wasRunningBefore,
        bool isStopped,
        out int writeMask)
    {
        writeMask = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_service_restore_writes(
                (byte)(originalStart.HasValue ? 1 : 0),
                originalStart ?? 0,
                liveStart,
                (byte)(wasRunningBefore ? 1 : 0),
                (byte)(isStopped ? 1 : 0));
            if (verdict is < 0 or > 3)
                return false;
            writeMask = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanServiceCandidateApply(
        bool isStopped,
        bool canStop,
        int? originalStart,
        out int planCode)
    {
        planCode = 0;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_plan_service_candidate_apply(
                (byte)(isStopped ? 1 : 0),
                (byte)(canStop ? 1 : 0),
                (byte)(originalStart.HasValue ? 1 : 0),
                originalStart ?? 0);
            if (verdict != SvcApplyRejectCannotStop && verdict is < 0 or > 3)
                return false;
            planCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
