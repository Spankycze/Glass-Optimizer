using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunUiStartupSinglePassParitySmokePhase()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancellationRows = new[] { new StartupEntry(
            "cancel", "Steam", "steam.exe",
            Microsoft.Win32.RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Run",
            true, "Steam", @"C:\Apps\Steam.exe") };
        Span<int> scratchTotal = stackalloc int[Definitions.Length];
        Span<int> scratchEnabled = stackalloc int[Definitions.Length];
        try
        {
            CountStartupMatches(cancellationRows, Definitions,
                scratchTotal, scratchEnabled, cancellation.Token);
            return false;
        }
        catch (OperationCanceledException) { }
        return true;
    }
}
