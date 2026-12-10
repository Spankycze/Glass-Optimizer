using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public static partial class Program
{

    [STAThread]
    public static void MainPhase(string[] args)
    {
        if (HasArg(args, "--ai-agent"))
        {
            if (TryForwardToRuntimeHost("--ai-agent"))
                return;

            FanProfileService.RunAiAgentAsync().GetAwaiter().GetResult();
            return;
        }

        if (HasArg(args, "--fan-watchdog"))
        {
            if (TryForwardToRuntimeHost("--fan-watchdog"))
                return;

            FanProfileService.RunWatchdogAsync().GetAwaiter().GetResult();
            return;
        }

        if (HasArg(args, "--provision-hardware-bridge"))
        {
            // The installer gives this call 12 s. Handle it before WinUI
            // startup: a cold post-install launch (AV scans, JIT) can miss
            // the timeout before OnLaunched ever reaches the branch.
            Environment.Exit(ProvisionHardwareBridge());
        }

        // Privileged actions must not pay for the WinUI application they never
        // use: measured 297 ms -> 127 ms median for the same worker round trip.
        if (WorkerHostService.IsWorkerRequest(args))
            Environment.Exit(RunWorker(args));

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(
                DispatcherQueue.GetForCurrentThread());
            System.Threading.SynchronizationContext.SetSynchronizationContext(context);
            var app = new App();
            GC.KeepAlive(app);
        });
    }
}
