using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

public static class SafeModeLauncherService
{
    public static void RestartInSafeMode()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Nelze zjistit cestu aplikace.");
        int currentPid = Environment.ProcessId;
        if (!ProcessRunner.StartDetached(exe, $"--safe-mode --handoff-pid={currentPid}", useShellExecute: true))
            throw new InvalidOperationException("Safe Mode instanci se nepodařilo spustit.");
        Environment.Exit(0);
    }
}
