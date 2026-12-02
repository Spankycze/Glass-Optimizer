using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ForegroundResponseProbeInput
    {
        public long UpdatedTicks, NowTicks;
        public int Workload, ForegroundPid;
        public byte Enabled, Present, UpdatedKind, NowKind, GameActive;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ForegroundResponseSnapshot
    {
        public long ObservedTicks, WindowHandle;
        public double RoundTripMs;
        public int ForegroundPid;
        public byte Present, RoundTripPresent;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ForegroundResponseWindow
    {
        public double TotalMs, MinimumMs, MaximumMs;
        public long LastUpdatedTicks, WindowHandle;
        public int Count;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_foreground_response_can_probe(in ForegroundResponseProbeInput input,
        [MarshalAs(UnmanagedType.LPWStr)] string? foreground, uint foregroundLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_foreground_response_sample(uint query, in ForegroundResponseSnapshot sample,
        int expectedPid, long expectedWindowHandle, long phaseSince, long now,
        [MarshalAs(UnmanagedType.LPWStr)] string? reason, uint reasonLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_foreground_response_windows(uint query, in ForegroundResponseWindow baseline,
        in ForegroundResponseWindow candidate, in ForegroundResponseWindow restored);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_foreground_response_add(in ForegroundResponseWindow current,
        in ForegroundResponseSnapshot sample, int expectedPid, long phaseSince, long now,
        out ForegroundResponseWindow next);

    private static ForegroundResponseSnapshot MapForegroundResponse(AiForegroundWindowResponsePolicy.Snapshot? sample) => new()
    {
        ObservedTicks = sample?.ObservedUtc.Ticks ?? 0,
        WindowHandle = sample?.WindowHandle ?? 0,
        RoundTripMs = sample?.RoundTripMs ?? 0,
        ForegroundPid = sample?.ForegroundPid ?? 0,
        Present = (byte)(sample is null ? 0 : 1),
        RoundTripPresent = (byte)(sample?.RoundTripMs.HasValue == true ? 1 : 0)
    };

    private static ForegroundResponseWindow MapForegroundResponse(AiForegroundWindowResponsePolicy.Window window) => new()
    {
        TotalMs = window.TotalMs,
        MinimumMs = window.MinimumMs,
        MaximumMs = window.MaximumMs,
        LastUpdatedTicks = window.LastUpdatedUtc.Ticks,
        WindowHandle = window.WindowHandle,
        Count = window.Count
    };

    internal static bool ForegroundResponseCanProbe(bool aiEnabled, AdaptivePowerRuntimeStatus? power,
        AiWorkloadClass workload, DateTime nowUtc)
    {
        try
        {
            if (!IsAvailable || Version < RuntimePolicyAbi) return false;
            DateTime updated = power?.UpdatedUtc ?? DateTime.MinValue;
            var input = new ForegroundResponseProbeInput
            {
                UpdatedTicks = updated.Ticks,
                NowTicks = nowUtc.Ticks,
                Workload = (int)workload,
                ForegroundPid = power?.ForegroundProcessId ?? 0,
                Enabled = (byte)(aiEnabled ? 1 : 0),
                Present = (byte)(power is null ? 0 : 1),
                UpdatedKind = (byte)updated.Kind,
                NowKind = (byte)nowUtc.Kind,
                GameActive = (byte)(power?.GameActive == true ? 1 : 0)
            };
            string? foreground = power?.ForegroundProcess;
            int result = spanky_ai_foreground_response_can_probe(in input, foreground, (uint)(foreground?.Length ?? 0));
            if (result == -3)
                throw new ArgumentOutOfRangeException(nameof(nowUtc), nowUtc,
                    "The status freshness deadline exceeds DateTime.MaxValue.");
            return result == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool ForegroundResponseSample(uint query, AiForegroundWindowResponsePolicy.Snapshot? sample,
        int expectedPid, long expectedWindowHandle, DateTime phaseSinceUtc, DateTime nowUtc)
    {
        bool unsafeOnFailure = query is 1 or 2;
        try
        {
            if (!IsAvailable || Version < RuntimePolicyAbi) return unsafeOnFailure;
            var input = MapForegroundResponse(sample);
            // FreshValid never marshals a string or allocates a managed buffer.
            string? reason = query is 1 or 3 ? sample?.Reason : null;
            int result = spanky_ai_foreground_response_sample(query, in input, expectedPid, expectedWindowHandle,
                phaseSinceUtc.Ticks, nowUtc.Ticks, reason, (uint)(reason?.Length ?? 0));
            return result is 0 or 1 ? result == 1 : unsafeOnFailure;
        }
        catch (EntryPointNotFoundException) { _available = false; return unsafeOnFailure; }
        catch (DllNotFoundException) { _available = false; return unsafeOnFailure; }
        catch (BadImageFormatException) { _available = false; return unsafeOnFailure; }
    }

    internal static bool ForegroundResponseWindows(uint query, AiForegroundWindowResponsePolicy.Window baseline,
        AiForegroundWindowResponsePolicy.Window candidate, AiForegroundWindowResponsePolicy.Window restored)
    {
        bool unsafeOnFailure = query == 1;
        try
        {
            if (!IsAvailable || Version < RuntimePolicyAbi) return unsafeOnFailure;
            var a = MapForegroundResponse(baseline);
            var b = MapForegroundResponse(candidate);
            var restoredA = MapForegroundResponse(restored);
            int result = spanky_ai_foreground_response_windows(query, in a, in b, in restoredA);
            return result is 0 or 1 ? result == 1 : unsafeOnFailure;
        }
        catch (EntryPointNotFoundException) { _available = false; return unsafeOnFailure; }
        catch (DllNotFoundException) { _available = false; return unsafeOnFailure; }
        catch (BadImageFormatException) { _available = false; return unsafeOnFailure; }
    }

    internal static AiForegroundWindowResponsePolicy.Window ForegroundResponseAdd(
        AiForegroundWindowResponsePolicy.Window current, AiForegroundWindowResponsePolicy.Snapshot? sample,
        int expectedPid, DateTime phaseSinceUtc, DateTime nowUtc)
    {
        try
        {
            RequireRuntimePolicy();
            var window = MapForegroundResponse(current);
            var input = MapForegroundResponse(sample);
            int result = spanky_ai_foreground_response_add(in window, in input, expectedPid,
                phaseSinceUtc.Ticks, nowUtc.Ticks, out var next);
            if (result == 0) return current;
            if (result != 1)
                throw new InvalidOperationException("NativeCore rejected foreground response evidence; window preserved.");
            // Preserve the complete DateTime, including its original Kind/local ambiguity.
            return new(next.Count, next.TotalMs, next.MinimumMs, next.MaximumMs,
                sample!.ObservedUtc, next.WindowHandle);
        }
        catch (EntryPointNotFoundException) { _available = false; throw; }
        catch (DllNotFoundException) { _available = false; throw; }
        catch (BadImageFormatException) { _available = false; throw; }
    }
}
