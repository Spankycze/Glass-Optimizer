using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Explorer helpers must run before WinUI startup and without a shell process.
        if (ContextMenuNativeActions.TryHandle(args)) return;

        // The machine-wide data root feeds SYSTEM tasks (power-plan guard),
        // AI ownership journals and the local update bridge. Never leave it
        // writable by standard users, even on an older installation.
        DataRootSecurityService.EnsureHardenedAcl();

        if (HasArg(args, "--background-update"))
        {
            BackgroundUpdateService.RunOnceAsync().GetAwaiter().GetResult();
            return;
        }

        if (HasArg(args, "--fan-agent"))
        {
            if (TryForwardToRuntimeHost("--fan-agent"))
                return;

            FanProfileService.RunAgentAsync().GetAwaiter().GetResult();
            return;
        }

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

    // The worker thread carries no SynchronizationContext, so await continuations
    // run on the pool instead of a dispatcher nobody pumps. Blocking here matches
    // the other pre-WinUI CLI branches.
    private static int RunWorker(string[] args)
    {
        int exitCode = 0;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (!WorkerHostService.TryHandleAsync(args).GetAwaiter().GetResult()) exitCode = 70;
            }
            catch (Exception ex)
            {
                failure = ex;
                exitCode = 70;
            }
        })
        { IsBackground = false };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        if (failure != null) LogService.Error("worker-ipc", "EARLY_WORKER_FAILED", failure);
        return exitCode;
    }

    private static int ProvisionHardwareBridge()    {
        string protectedRuntimeHost = Path.Combine(
            AppContext.BaseDirectory,
            "SpankyhoOptimizer.RuntimeHost.exe");
        var started = Stopwatch.StartNew();
        HardwareTelemetryBridgeService.EnsureRegisteredBestEffort(protectedRuntimeHost);
        bool bridgeReady = false;
        for (int attempt = 0; attempt < 40 && !bridgeReady; attempt++)
        {
            if (HardwareTelemetryBridgeService.TryReadFreshCurrentVersion(TimeSpan.FromSeconds(8)) != null)
                bridgeReady = true;
            else
                Thread.Sleep(200);
        }
        if (bridgeReady)
            HardwareTelemetryBridgeService.CleanupLegacyStagedCopiesBestEffort();

        // The setup module is intentional: INFO records for hot hardware
        // modules are dropped outside performance diagnostics.
        LogService.Info("setup",
            $"HARDWARE_BRIDGE_PROVISION base={AppContext.BaseDirectory} " +
            $"ready={bridgeReady} ms={started.ElapsedMilliseconds}");
        return bridgeReady ? 0 : 42;
    }

    private static bool TryForwardToRuntimeHost(string argument)
    {
        try
        {
            string host = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.RuntimeHost.exe");
            if (!File.Exists(host))
                return false;

            using Process? started = Process.Start(new ProcessStartInfo
            {
                FileName = host,
                Arguments = argument,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return started != null;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasArg(string[] args, string value)
    {
        foreach (string arg in args)
            if (string.Equals(arg, value, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
