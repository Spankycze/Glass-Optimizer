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

    internal static bool TryAiBlockedClassify(string? reason, out int category)
    {
        category = 4;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_blocked_classify(reason);
            if (result is < 0 or > 4) return false;
            category = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRequiresManualRecovery(string? reason, out bool required)
    {
        required = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_requires_manual_recovery(reason);
            if (result is < 0 or > 1) return false;
            required = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsPassiveObservation(AiItemEvidence evidence, out bool passive)
    {
        passive = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_passive_observation(ref evidence);
            if (result is < 0 or > 1) return false;
            passive = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCountsAsBlocked(AiItemEvidence evidence, out bool blocked)
    {
        blocked = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_counts_as_blocked(ref evidence);
            if (result is < 0 or > 1) return false;
            blocked = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiBlockedCount(
        AiItemEvidence[] evidence, int count,
        out int protectedItems, out int unavailable, out int other,
        out int observed, out int recentlyUsed, out int candidates, out int unreadable)
    {
        protectedItems = 0; unavailable = 0; other = 0;
        observed = 0; recentlyUsed = 0; candidates = 0; unreadable = 0;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_blocked_count(
                    nativeEvs, (uint)count, out int prot, out int unav, out int oth,
                    out int obs, out int recent, out int cand, out int unread) != 0)
                return false;
            protectedItems = prot; unavailable = unav; other = oth;
            observed = obs; recentlyUsed = recent; candidates = cand; unreadable = unread;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasRecentDemand(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool demand)
    {
        demand = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_recent_demand(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            demand = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLastConfirmedUse(
        DateTime? priorUtc, int currentUsage, long nowTicks, byte nowKind, out DateTime? use)
    {
        use = priorUtc;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(priorUtc, out long priorTicks, out byte priorKind);
        try
        {
            if (spanky_ai_last_confirmed_use(
                    (byte)(priorUtc.HasValue ? 1 : 0), priorTicks, priorKind, currentUsage,
                    nowTicks, nowKind, out byte present, out long ticks, out byte kind) != 0)
                return false;
            use = DecodeDateTime(present, ticks, kind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiEffectiveUsage(
        int currentUsage, DateTime? lastUsedUtc, long nowTicks, byte nowKind, out int usage)
    {
        usage = currentUsage;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(lastUsedUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_effective_usage(
                currentUsage, (byte)(lastUsedUtc.HasValue ? 1 : 0), lastTicks, lastKind,
                nowTicks, nowKind);
            if (result is < 0 or > 2) return false;
            usage = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
