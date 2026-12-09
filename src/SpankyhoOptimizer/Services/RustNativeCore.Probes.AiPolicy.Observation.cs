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

    internal static bool TryAiObservationWasRecentlyStarted(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, int liveStatus, long nowTicks, byte nowKind, out bool started)
    {
        started = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_was_recently_started(
                (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                samples, (byte)(wasRunning ? 1 : 0), liveStatus, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            started = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationNext(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, byte nowKind, bool running,
        out long outFirstTicks, out byte outFirstKind, out long outLastTicks, out byte outLastKind,
        out int outSamples, out bool outWasRunning)
    {
        outFirstTicks = nowTicks; outFirstKind = nowKind;
        outLastTicks = nowTicks; outLastKind = nowKind;
        outSamples = 1; outWasRunning = running;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_observation_next(
                    (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                    samples, (byte)(wasRunning ? 1 : 0), nowTicks, nowKind, (byte)(running ? 1 : 0),
                    out long first, out byte firstKindOut, out long last, out byte lastKindOut,
                    out int samplesOut, out byte wasRunningOut) != 0)
                return false;
            if (firstKindOut > 2 || lastKindOut > 2) return false;
            outFirstTicks = first; outFirstKind = firstKindOut;
            outLastTicks = last; outLastKind = lastKindOut;
            outSamples = samplesOut; outWasRunning = wasRunningOut != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasLongStoppedObservation(
        long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, out bool longStopped)
    {
        longStopped = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_long_stopped_observation(
                firstTicks, firstKind, lastTicks, lastKind, samples,
                (byte)(wasRunning ? 1 : 0), nowTicks);
            if (result is < 0 or > 1) return false;
            longStopped = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeDue(
        DateTime? lastProbeUtc, long nowTicks, byte nowKind, out bool due)
    {
        due = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(lastProbeUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_probe_due(
                (byte)(lastProbeUtc.HasValue ? 1 : 0), lastTicks, lastKind, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            due = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeMustRefresh(
        bool deviceProbeDue, bool prevPresent, long prevFirstTicks, long prevLastTicks,
        int prevSamples, bool prevWasRunning,
        long nextFirstTicks, long nextLastTicks, int nextSamples, bool nextWasRunning,
        out bool refresh)
    {
        refresh = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_probe_must_refresh(
                (byte)(deviceProbeDue ? 1 : 0), (byte)(prevPresent ? 1 : 0),
                prevFirstTicks, prevLastTicks, prevSamples, (byte)(prevWasRunning ? 1 : 0),
                nextFirstTicks, nextLastTicks, nextSamples, (byte)(nextWasRunning ? 1 : 0));
            if (result is < 0 or > 1) return false;
            refresh = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
