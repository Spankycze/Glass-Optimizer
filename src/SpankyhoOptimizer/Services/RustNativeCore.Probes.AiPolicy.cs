using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryAiOrderedIndices(
        string? kind, string?[] ids, int count, int rotationCursor,
        AiItemEvidence[] evidence, long nowTicks, byte nowKind, int[] order)
    {
        if (count is < 0 or > 4096 || ids.Length != count ||
            evidence.Length != count || order.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            // Empty managed arrays may marshal as NULL; native skips them at
            // count 0 but a valid pointer keeps the slice contract explicit.
            string?[] nativeIds = count == 0 ? new string?[1] : ids;
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_ordered_indices(
                    kind, nativeIds, (uint)count, rotationCursor, nativeEvs,
                    nowTicks, nowKind, order) != 0)
                return false;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIndexAt(int cursor, int offset, int count, out int index)
    {
        index = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            index = spanky_ai_index_at(cursor, offset, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextCursor(int cursor, int count, out int next)
    {
        next = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_cursor(cursor, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextFailureCount(int current, out int next)
    {
        next = current >= 3 ? 3 : Math.Max(0, current);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_failure_count(current);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRetryCooldownTicks(int failureCount, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_retry_cooldown_ticks(failureCount);
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRollbacksAfterRestore(int previous, bool externallyNeeded, out int rollbacks)
    {
        rollbacks = Math.Max(0, previous);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_rollbacks_after_restore(previous, (byte)(externallyNeeded ? 1 : 0));
            if (result < 0) return false;
            rollbacks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRestoreCooldownTicks(int rollbackCount, bool externallyNeeded, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_restore_cooldown_ticks(rollbackCount, (byte)(externallyNeeded ? 1 : 0));
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiShouldDeferForCooldown(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool defer)
    {
        defer = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_should_defer_for_cooldown(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            defer = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsMeasuredNoBenefit(
        bool ready, bool accepted, string? reason, out bool noBenefit)
    {
        noBenefit = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_measured_no_benefit(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), reason);
            if (result is < 0 or > 1) return false;
            noBenefit = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiAfterRestoreEvidence(
        bool externallyNeeded, double abs, double percent,
        double? ramMiB, DateTime? proofUtc,
        out double outAbs, out double outPercent, out double? outRam, out DateTime? outProof)
    {
        outAbs = abs; outPercent = percent; outRam = ramMiB; outProof = proofUtc;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(proofUtc, out long proofTicks, out byte proofKind);
        try
        {
            if (spanky_ai_after_restore_evidence(
                    (byte)(externallyNeeded ? 1 : 0), abs, percent,
                    (byte)(ramMiB.HasValue ? 1 : 0), ramMiB ?? 0,
                    (byte)(proofUtc.HasValue ? 1 : 0), proofTicks, proofKind,
                    out double newAbs, out double newPercent, out byte newRamPresent,
                    out double newRam, out byte newProofPresent, out long newProofTicks,
                    out byte newProofKind) != 0)
                return false;
            outAbs = newAbs; outPercent = newPercent;
            outRam = newRamPresent != 0 ? newRam : null;
            outProof = DecodeDateTime(newProofPresent, newProofTicks, newProofKind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
