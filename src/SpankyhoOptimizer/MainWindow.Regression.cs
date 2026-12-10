using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    public async Task RunRegressionSmokeTestAsync(int repeatedNavigationPasses = 3)
    {
        if (repeatedNavigationPasses is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(repeatedNavigationPasses));

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var token = cts.Token;
        LogService.Info("regression", "REGRESSION start");
        ValidateDialogLayoutSmoke();

        for (int pass = 1; pass <= repeatedNavigationPasses; pass++)
        {
            foreach (string key in CatalogService.Sections.Select(x => x.Key))
            {
                token.ThrowIfCancellationRequested();
                if (_subOptions.TryGetValue(key, out var subs))
                {
                    foreach (string sub in subs)
                    {
                        _sub = sub;
                        await ShowSectionAsync(key);
                        EnsureNavigationHealthy(key + "/" + sub);
                        await Task.Yield();
                    }
                }
                else
                {
                    await ShowSectionAsync(key);
                    EnsureNavigationHealthy(key);
                    await Task.Yield();
                }
            }
            // One short settle per complete pass is enough to drain dispatcher work;
            // avoid paying a timer quantum after every individual navigation.
            await Task.Delay(75, token);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            PerformanceTelemetryService.SnapshotMemory("regression-pass-" + pass);
        }
        await RunRegressionSmokeTestAsyncPhase(repeatedNavigationPasses, token);
    }

    public async Task RunLeakAndCancellationAuditAsync()
    {
        var baseline = PerformanceTelemetryService.GetSnapshot();
        for (int pass = 0; pass < 4; pass++)
        {
            var a = ShowSectionAsync("network");
            await Task.Delay(8);
            var b = ShowSectionAsync("storage");
            await Task.Delay(8);
            var c = ShowSectionAsync("gpu");
            await Task.WhenAll(a, b, c);
            await ShowSectionAsync("settings");
            EnsureNavigationHealthy("settings");
            await Task.Delay(60);
        }
        await Task.Delay(300);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var final = PerformanceTelemetryService.GetSnapshot();
        long wsDelta = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateDelta = final.PrivateMb - baseline.PrivateMb;
        long managedDelta = final.ManagedMb - baseline.ManagedMb;
        int handleDelta = final.Handles - baseline.Handles;
        LogService.Info("perf", $"LEAK_AUDIT wsDelta={wsDelta}MB privateDelta={privateDelta}MB managedDelta={managedDelta}MB handleDelta={handleDelta}");
        if (wsDelta > 96 || managedDelta > 48 || handleDelta > 250)
            throw new InvalidOperationException($"Leak audit exceeded threshold: ws={wsDelta}MB managed={managedDelta}MB handles={handleDelta}");
    }

    public async Task RunSoakAuditAsync(bool settleStartup = false)
    {
        await RunSoakAuditAsyncPhase(settleStartup);
    }
    public async Task RunDirtyRefreshCoalescingSmokeAsync()
    {
        Interlocked.Exchange(ref _dirtyRefreshQueued, 0);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
            QueueDirtyStateRefresh();
        sw.Stop();

        if (Volatile.Read(ref _dirtyRefreshQueued) != 1)
            throw new InvalidOperationException("Dirty refresh burst was not coalesced into one queued refresh.");

        await Task.Yield();
        if (Volatile.Read(ref _dirtyRefreshQueued) != 0)
        {
            await Task.Delay(10);
            if (Volatile.Read(ref _dirtyRefreshQueued) != 0)
                throw new InvalidOperationException("Queued dirty refresh did not drain.");
        }

        LogService.Info("perf", $"DIRTY_REFRESH_COALESCE_SMOKE_OK calls=1000 enqueueMs={sw.Elapsed.TotalMilliseconds:F3}");
    }

    public async Task RunUserNavigationNoOpSmokeAsync()
    {
        await ShowSectionAsync("system");
        int mainGeneration = _navigationGeneration;
        // The System page now attaches its first visual root in the existing
        // Low-priority deferred build. Capturing Children[0] before that turn
        // compares a valid empty shell with the later first root and falsely
        // reports a rebuild caused by the active-navigation no-op.
        // Wait for an actual cached and attached root, then verify it remains
        // reference-stable for all 1000 redundant UI clicks.
        for (int i = 0; i < 80 && (_systemPageCache == null ||
             _systemVirtualHost == null || !ContentStack.Children.Contains(_systemVirtualHost)); i++)
            await Task.Delay(25);
        if (_systemPageCache == null || _systemVirtualHost == null ||
            !ContentStack.Children.Contains(_systemVirtualHost))
            throw new InvalidOperationException("System page did not finish attaching its deferred root before active-navigation test.");
        if (_navigationGeneration != mainGeneration)
            throw new InvalidOperationException("System deferred-root materialization changed navigation generation.");
        object? mainRoot = ContentStack.Children.Count > 0 ? ContentStack.Children[0] : null;

        var mainNoOp = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
            await NavigateMainSectionFromUiAsync("system");
        mainNoOp.Stop();

        if (_navigationGeneration != mainGeneration)
            throw new InvalidOperationException("Active main navigation triggered a redundant navigation generation.");
        if (ContentStack.Children.Count == 0 || !ReferenceEquals(ContentStack.Children[0], mainRoot))
            throw new InvalidOperationException("Active main navigation rebuilt the current visual tree.");

        LogService.Info("perf", $"USER_NAV_NOOP_SMOKE_OK main1000Ms={mainNoOp.Elapsed.TotalMilliseconds:F3}");
    }


}
