using System;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Persisted evidence of continuous scheduler observations for an optional Windows feature.
/// Stopped is not equivalent to unused. This policy never authorizes a service change.
/// </summary>
internal readonly record struct AiOptionalFeatureObservation(
    DateTime FirstUtc, DateTime LastUtc, int Samples, bool WasRunning);

internal static class AiOptionalFeatureObservationPolicy
{
    internal static readonly TimeSpan SampleInterval = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan MaximumGap = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan LongObservationWindow = TimeSpan.FromHours(6);

    // NativeCore-only. Without the core a transition is treated as fresh
    // demand (protective) and observation evidence restarts instead of
    // crediting an unverifiable prior window.
    internal static bool WasRecentlyActivated(
        AiOptionalFeatureObservation? previous, bool running, DateTime nowUtc)
    {
        AiOptionalFeatureObservation old = previous ?? default;
        return !RustNativeCore.TryAiObservationWasRecentlyActivated(
            previous.HasValue, old.FirstUtc.Ticks, (byte)old.FirstUtc.Kind,
            old.LastUtc.Ticks, (byte)old.LastUtc.Kind, old.Samples, old.WasRunning,
            running, nowUtc.Ticks, (byte)nowUtc.Kind, out bool activated) || activated;
    }

    internal static bool WasRecentlyStarted(
        AiOptionalFeatureObservation? previous,
        ServiceControllerStatus liveStatus, DateTime nowUtc)
    {
        AiOptionalFeatureObservation old = previous ?? default;
        return !RustNativeCore.TryAiObservationWasRecentlyStarted(
            previous.HasValue, old.FirstUtc.Ticks, (byte)old.FirstUtc.Kind,
            old.LastUtc.Ticks, (byte)old.LastUtc.Kind, old.Samples, old.WasRunning,
            (int)liveStatus, nowUtc.Ticks, (byte)nowUtc.Kind, out bool started) || started;
    }

    internal static AiOptionalFeatureObservation Next(
        AiOptionalFeatureObservation? previous, DateTime nowUtc, bool running)
    {
        AiOptionalFeatureObservation old = previous ?? default;
        if (RustNativeCore.TryAiObservationNext(
                previous.HasValue, old.FirstUtc.Ticks, (byte)old.FirstUtc.Kind,
                old.LastUtc.Ticks, (byte)old.LastUtc.Kind, old.Samples, old.WasRunning,
                nowUtc.Ticks, (byte)nowUtc.Kind, running,
                out long firstTicks, out byte firstKind, out long lastTicks, out byte lastKind,
                out int samples, out bool wasRunning))
            return new(
                new DateTime(firstTicks, (DateTimeKind)firstKind),
                new DateTime(lastTicks, (DateTimeKind)lastKind),
                samples, wasRunning);
        return new(nowUtc, nowUtc, 1, running);
    }

    internal static bool HasLongStoppedObservation(
        AiOptionalFeatureObservation observation, DateTime nowUtc) =>
        RustNativeCore.TryAiHasLongStoppedObservation(
            observation.FirstUtc.Ticks, (byte)observation.FirstUtc.Kind,
            observation.LastUtc.Ticks, (byte)observation.LastUtc.Kind,
            observation.Samples, observation.WasRunning, nowUtc.Ticks, out bool longStopped) &&
        longStopped;
}