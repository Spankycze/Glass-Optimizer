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
        var services = await new ServiceCatalogService().GetAsync();
        if (services.Count == 0) throw new InvalidOperationException("Regression: seznam služeb je prázdný.");
        LogService.Info("regression", $"Services={services.Count}");

        var tasks = await new TaskSchedulerService().GetBasicAsync();
        if (tasks.Count == 0) throw new InvalidOperationException("Regression: Task Scheduler inventář je prázdný.");
        LogService.Info("regression", $"Tasks={tasks.Count}");

        var gpu = await GpuDriverService.DetectPrimaryGpuAsync(token);
        if (gpu == null) throw new InvalidOperationException("Regression: GPU nebyla detekována.");
        LogService.Info("regression", $"GPU={gpu.Name} driver={gpu.DisplayVersion}");

        LogService.Info("regression", "CHECKPOINT power-before");
        var power = await ProcessRunner.RunAsync("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), token);
        LogService.Info("regression", "CHECKPOINT power-after");
        if (!power.Success || string.IsNullOrWhiteSpace(power.StdOut))
            throw new InvalidOperationException("Regression: active power plan nelze načíst.");

        await PowerPlanStateService.ReadAsync(token);
        InvalidatePowerPageCache();
        await ShowSectionAsync("power");
        int powerGeneration = _navigationGeneration;
        object? powerRoot = ContentStack.Children.Count > 0 ? ContentStack.Children[0] : null;
        for (int i = 0; i < 100; i++)
            await ShowSectionAsync("power");
        if (_navigationGeneration != powerGeneration || ContentStack.Children.Count == 0 ||
            !ReferenceEquals(ContentStack.Children[0], powerRoot))
            throw new InvalidOperationException("Regression: fresh Power page did not use same-section fast-path.");
        LogService.Info("perf", "POWER_SAME_SECTION_FASTPATH_SMOKE_OK calls=100");

        LogService.Info("regression", "CHECKPOINT nic-before");
        string nic = await PerformanceProfilesService.GetNicPerformanceSummaryAsync(token);
        LogService.Info("regression", "CHECKPOINT nic-after");
        if (string.IsNullOrWhiteSpace(nic)) throw new InvalidOperationException("Regression: NIC summary je prázdné.");

        LogService.Info("regression", "CHECKPOINT exo-before");
        await RunExostenzaInstallPopupAsync(true);
        LogService.Info("regression", "CHECKPOINT exo-after");
        await Task.Delay(60, token);
        LogService.Info("regression", "CHECKPOINT ai-before");
        await RunAiProgressUiSmokeAsync(token);
        LogService.Info("regression", "CHECKPOINT ai-after");
        await Task.Delay(60, token);
        LogService.Info("regression", "CHECKPOINT debloat-before");
        await RunDebloatProgressUiSmokeAsync(token);
        LogService.Info("regression", "CHECKPOINT debloat-after");
        await Task.Delay(60, token);
        PerformanceTelemetryService.SnapshotMemory("regression-final");
        LogService.Info("regression", $"REGRESSION_SMOKE_OK navigationPasses={repeatedNavigationPasses}");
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
        if (settleStartup)
        {
            await Task.Delay(6500);
            LogService.Info("perf", "SOAK_SETTLE_OK startupDeferredWorkWindowMs=6500");
        }

        string[] sections = { "network", "storage", "gpu", "power", "settings" };
        // Warm WinUI/Composition/native caches before the retention baseline.
        var cold = PerformanceTelemetryService.GetSnapshot();
        for (int warmCycle = 0; warmCycle < 3; warmCycle++)
        {
            foreach (string section in sections)
            {
                await ShowSectionAsync(section);
                await Task.Yield();
            }
        }
        await Task.Delay(450);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var baseline = PerformanceTelemetryService.GetSnapshot();
        LogService.Info("perf", $"SOAK_WARMUP wsDelta={baseline.WorkingSetMb - cold.WorkingSetMb}MB privateDelta={baseline.PrivateMb - cold.PrivateMb}MB managedDelta={baseline.ManagedMb - cold.ManagedMb}MB handleDelta={baseline.Handles - cold.Handles}");
        int navigations = 0;
        var sectionHandleDelta = sections.ToDictionary(x => x, _ => 0, StringComparer.OrdinalIgnoreCase);
        var sectionPrivateDelta = sections.ToDictionary(x => x, _ => 0L, StringComparer.OrdinalIgnoreCase);
        var sectionTotalMs = sections.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        var sectionMaxMs = sections.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        for (int cycle = 0; cycle < 20; cycle++)
        {
            foreach (string section in sections)
            {
                var beforeSection = PerformanceTelemetryService.GetSnapshot();
                long navigationStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                await ShowSectionAsync(section);
                double navigationMs = System.Diagnostics.Stopwatch.GetElapsedTime(navigationStarted).TotalMilliseconds;
                sectionTotalMs[section] += navigationMs;
                sectionMaxMs[section] = Math.Max(sectionMaxMs[section], navigationMs);
                EnsureNavigationHealthy(section);
                navigations++;
                await Task.Yield();
                var afterSection = PerformanceTelemetryService.GetSnapshot();
                sectionHandleDelta[section] += afterSection.Handles - beforeSection.Handles;
                sectionPrivateDelta[section] += afterSection.PrivateMb - beforeSection.PrivateMb;
                if (cycle == 19)
                {
                    LogService.Info("perf", $"SOAK_SECTION section={section} privateDelta={afterSection.PrivateMb - beforeSection.PrivateMb}MB wsDelta={afterSection.WorkingSetMb - beforeSection.WorkingSetMb}MB managedDelta={afterSection.ManagedMb - beforeSection.ManagedMb}MB handleDelta={afterSection.Handles - beforeSection.Handles} cumulativeHandleDelta={sectionHandleDelta[section]} cumulativePrivateDelta={sectionPrivateDelta[section]}MB");
                }
            }
            if (cycle is 0 or 4 or 9 or 14 or 19)
            {
                var checkpoint = PerformanceTelemetryService.GetSnapshot();
                LogService.Info("perf", $"SOAK_CHECK cycle={cycle + 1} ws={checkpoint.WorkingSetMb}MB private={checkpoint.PrivateMb}MB managed={checkpoint.ManagedMb}MB handles={checkpoint.Handles}");
            }
            // Give deferred work a wall-clock opportunity once per cycle rather than after all 5 navigations.
            await Task.Delay(5);
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var final = PerformanceTelemetryService.GetSnapshot();
        long ws = final.WorkingSetMb - baseline.WorkingSetMb;
        long privateMb = final.PrivateMb - baseline.PrivateMb;
        long managed = final.ManagedMb - baseline.ManagedMb;
        int handles = final.Handles - baseline.Handles;
        foreach (string section in sections)
            LogService.Info("perf", $"SOAK_NAV_TIMING section={section} runs=20 avgMs={sectionTotalMs[section] / 20.0:F3} maxMs={sectionMaxMs[section]:F3}");
        LogService.Info("perf", $"SOAK_AUDIT navigations={navigations} wsDelta={ws}MB privateDelta={privateMb}MB managedDelta={managed}MB handleDelta={handles}");
        if (ws > 128 || managed > 64 || handles > 300)
            throw new InvalidOperationException($"Soak audit exceeded threshold: nav={navigations} ws={ws} managed={managed} handles={handles}");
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
