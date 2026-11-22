using System;

namespace SpankyhoOptimizer.Services;

/// <summary>Fail-closed interpretation of the 32-bit Win32 last-input tick.
/// SendInput can occasionally report a future or out-of-order tick, which
/// otherwise looks like nearly 49.7 days of inactivity after uint wrap.
/// NativeCore-only: without the native core idle is never confirmed.</summary>
internal static class AiInputIdleEvidencePolicy
{
    internal static bool IsConfirmedIdle(uint nowTick, uint lastInputTick, TimeSpan threshold) =>
        RustNativeCore.TryAiInputIdleIsConfirmed(nowTick, lastInputTick, threshold, out bool confirmed) && confirmed;
}