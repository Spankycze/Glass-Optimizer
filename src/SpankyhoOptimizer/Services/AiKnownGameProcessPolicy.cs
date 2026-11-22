using System;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Conservative known-executable game recognition for automatic AI workload
/// protection. Names must identify a game binary, not a launcher, web browser,
/// game engine, anti-cheat or generic process name. No filesystem probe,
/// Windows settings write, or injected game hook is required.
/// The table and every admission rule live in NativeCore.
/// </summary>
internal static class AiKnownGameProcessPolicy
{
    internal static bool IsKnownGame(string? processName) =>
        RustNativeCore.IsKnownGameProcess(processName);
}
