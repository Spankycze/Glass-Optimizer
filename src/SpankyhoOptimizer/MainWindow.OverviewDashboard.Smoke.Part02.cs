using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task CompleteOverviewDashboardAsync(Task<OverviewSnapshot> snapshotTask,
        TextBlock cpu, TextBlock gpu, TextBlock ram, TextBlock disk, TextBlock os, TextBlock board,
        TextBlock power, TextBlock network, TextBlock driver, TextBlock history, TextBlock windows, CancellationToken token, int generation, Task<TweakBatchOverviewSnapshot>? injectedHistory = null)
    {
        var statusRefs = _overviewTextRefs;
        if (statusRefs == null || !ReferenceEquals(statusRefs.Os, os)) return;
        bool snapshotLoaded = false;
        try
        {
            await Task.Yield();
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            SafeTaskService.Forget(
                CompleteOverviewDriverAsync(driver, token, generation),
                "overview",
                "Deferred overview GPU driver");
            // Keep UI-owned status and tweak-cache reads on the WinUI dispatcher.
            // ConfigureAwait(false) here allowed continuations to enumerate live
            // List<TweakDefinition> values on a ThreadPool thread during navigation.
            var s = await snapshotTask;
            snapshotLoaded = true;
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
                SetOverviewTextIfChanged(cpu, s.Cpu);
                SetOverviewTextIfChanged(gpu, s.Gpu);
                SetOverviewTextIfChanged(ram, s.Ram);
                SetOverviewTextIfChanged(disk, s.Disk);
                SetOverviewTextIfChanged(os, s.Windows.Replace(" • 26H2", "\n26H2", StringComparison.OrdinalIgnoreCase));
                SetOverviewTextIfChanged(board, s.Motherboard);
                SetOverviewTextIfChanged(power, s.PowerPlan);
                SetOverviewTextIfChanged(network, s.Network);
                SetOverviewTextIfChanged(windows, s.Windows);

                if (_cpuGauge != null) SetOverviewTextIfChanged(_cpuGauge.SecondaryText, s.Cpu);
                if (_gpuGauge != null) SetOverviewTextIfChanged(_gpuGauge.SecondaryText, s.Gpu);
                if (_latestOverviewRamSample is { } liveRam)
                    UpdateOverviewRamSummary(liveRam);
                else if (_ramGauge != null) SetOverviewTextIfChanged(_ramGauge.SecondaryText, s.Ram);
                if (_diskGauge != null) SetOverviewTextIfChanged(_diskGauge.SecondaryText, s.Disk);
                if (_overviewHardwareCpuText != null) SetOverviewTextIfChanged(_overviewHardwareCpuText, s.Cpu);
                if (_overviewHardwareGpuText != null) SetOverviewTextIfChanged(_overviewHardwareGpuText, s.Gpu);
                if (_overviewHardwareRamText != null) SetOverviewTextIfChanged(_overviewHardwareRamText, string.IsNullOrWhiteSpace(s.RamHardware) ? s.Ram : s.RamHardware);
                if (_overviewHardwareDiskText != null) SetOverviewTextIfChanged(_overviewHardwareDiskText, s.Disk);
                ApplyOverviewSystemStatus(statusRefs, "●  Systém načten");
            });

            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            var tweakHistory = await (injectedHistory ?? TweakBatchHistoryService.ReadOverviewSnapshotAsync(4, 120, token));
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            var recent = tweakHistory.Recent;
            var expectedTweakStates = tweakHistory.ExpectedStates;
            var detectedTweakStates = GetDetectedTweakStates();
            var mergedTweakStates = MergeActiveTweakStates(expectedTweakStates, detectedTweakStates);
            int expectedActiveTweaks = expectedTweakStates.Count(x => x.Value);
            int detectedActiveTweaks = detectedTweakStates.Count(x => x.Value);
            int activeTweaks = mergedTweakStates.Count(x => x.Value);
            string activeSource = detectedTweakStates.Count > 0
                ? (expectedTweakStates.Count > 0
                    ? $"ověřeno {detectedTweakStates.Count} + historie"
                    : $"ověřeno {detectedTweakStates.Count}")
                : "historie";
            string activeLogSignature = $"{activeTweaks}|{expectedActiveTweaks}|{expectedTweakStates.Count}|{detectedActiveTweaks}|{detectedTweakStates.Count}|{mergedTweakStates.Count}";
            DateTime activeLogNow = DateTime.UtcNow;
            if (OverviewDiagnosticLogPolicy.ShouldLog(_overviewActiveTweaksLogSignature,
                    activeLogSignature, _overviewActiveTweaksLastLogUtc, activeLogNow))
            {
                _overviewActiveTweaksLogSignature = activeLogSignature;
                _overviewActiveTweaksLastLogUtc = activeLogNow;
                LogService.Info("overview",
                    $"OVERVIEW_ACTIVE_TWEAKS active={activeTweaks} expectedActive={expectedActiveTweaks} expectedKnown={expectedTweakStates.Count} detectedActive={detectedActiveTweaks} detectedKnown={detectedTweakStates.Count} mergedKnown={mergedTweakStates.Count}");
            }
            string historyText = BuildOverviewActiveTweakStatusText(
                activeTweaks,
                mergedTweakStates.Count,
                activeSource,
                recent.Length == 0 ? null : recent[0].Time);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
                SetOverviewTextIfChanged(history, historyText);
            });


        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || _windowLifetimeCts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("overview", "Overview data failed", ex);
            // Complete each independent card even when the other data source
            // fails: otherwise History remains at "Načítám..." indefinitely.
            // Ownership checks prevent an older navigation from repainting a
            // replacement Overview tree after cancellation or retry.
            if (snapshotLoaded)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (CanPublishOverviewStatus(statusRefs, token, generation))
                        SetOverviewTextIfChanged(history, "Historie tweaků je dočasně nedostupná");
                });
            }
            else
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (CanPublishOverviewStatus(statusRefs, token, generation))
                        ApplyOverviewSystemStatus(statusRefs, "●  Systém se nepodařilo načíst");
                });
            }
        }
    }

    private async Task CompleteOverviewDriverAsync(TextBlock driver, CancellationToken token, int generation, Task<GpuDriverInfo?>? injectedWarmCache = null)
    {
        var statusRefs = _overviewTextRefs;
        if (statusRefs == null || !ReferenceEquals(statusRefs.Driver, driver) ||
            !CanPublishOverviewStatus(statusRefs, token, generation)) return;
        try
        {
            if (_gpuDetectionGeneration == GpuDriverService.DetectionCacheGeneration && _gpuInfo != null)
            {
                string cachedVersion = _gpuInfo.DisplayVersion;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (CanPublishOverviewStatus(statusRefs, token, generation))
                    {
                        driver.Text = cachedVersion;
                        ApplyOverviewDriverStatus(statusRefs, string.IsNullOrWhiteSpace(cachedVersion) ? "●  Ovladač nezjištěn" : "●  Ovladač zjištěn");
                    }
                });
                return;
            }

            // A valid persisted GPU identity takes only a few milliseconds
            // and needs no 900ms startup deferral or registry/WMI detection.
            // Defer the *expensive* hardware probe only on a true cache miss.
            var timing = System.Diagnostics.Stopwatch.StartNew();
            SynchronizeGpuDetectionGeneration();
            long detectionGeneration = _gpuDetectionGeneration;
            var persisted = await (injectedWarmCache ?? GpuDriverService.TryWarmPersistentDetectionCacheAsync(token));
            // The cached driver and navigation ownership are WinUI-managed state.
            if (!DispatcherQueue.HasThreadAccess)
                throw new InvalidOperationException("Overview GPU warm-cache completion must resume on UI dispatcher.");
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            bool cacheHit = persisted != null &&
                detectionGeneration == GpuDriverService.DetectionCacheGeneration;
            GpuDriverInfo? gpuDriver;
            if (cacheHit)
            {
                gpuDriver = persisted;
                _gpuInfo = persisted;
            }
            else
            {
                // Protect the initial UI render from expensive driver detection,
                // while keeping cached status responsive on every navigation.
                await Task.Delay(900, token);
                if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
                gpuDriver = await GetOverviewGpuDriverAsync(token);
            }
            if (!CanPublishOverviewStatus(statusRefs, token, generation)) return;
            LogService.Info("performance",
                $"OVERVIEW_GPU_DRIVER_READY cacheHit={cacheHit} ms={timing.ElapsedMilliseconds} " +
                $"fallbackDeferred={!cacheHit}");
            DispatcherQueue.TryEnqueue(() =>
            {
                if (CanPublishOverviewStatus(statusRefs, token, generation))
                {
                    SetOverviewTextIfChanged(driver, gpuDriver == null ? "Driver nezjištěn" : gpuDriver.DisplayVersion);
                    ApplyOverviewDriverStatus(statusRefs, gpuDriver == null || string.IsNullOrWhiteSpace(gpuDriver.DisplayVersion)
                        ? "●  Ovladač nezjištěn" : "●  Ovladač zjištěn");
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || _windowLifetimeCts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("overview", "Overview GPU driver failed", ex);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (CanPublishOverviewStatus(statusRefs, token, generation))
                    ApplyOverviewDriverStatus(statusRefs, "●  Ovladač se nepodařilo načíst");
            });
        }
    }

    private bool CanPublishOverviewStatus(OverviewTextRefs owner, CancellationToken token, int generation) =>
        !_windowLifetimeCts.IsCancellationRequested && !token.IsCancellationRequested &&
        generation == _navigationGeneration && _section == "overview" && ReferenceEquals(owner, _overviewTextRefs);

    // UI-thread publication keeps completion even while the corresponding label does not exist.
    private void ApplyOverviewSystemStatus(OverviewTextRefs owner, string status)
    {
        owner.SystemStatus = status;
        if (ReferenceEquals(owner, _overviewTextRefs) && _overviewSystemStatusText != null)
            SetOverviewTextIfChanged(_overviewSystemStatusText, status);
    }

    private void ApplyOverviewDriverStatus(OverviewTextRefs owner, string status)
    {
        owner.DriverStatus = status;
        if (ReferenceEquals(owner, _overviewTextRefs) && _overviewDriverStatusText != null)
            SetOverviewTextIfChanged(_overviewDriverStatusText, status);
    }

    private void ReleaseOverviewGaugeVisuals()
    {
        ReleaseGauge(ref _cpuGauge);
        ReleaseGauge(ref _ramGauge);
        ReleaseGauge(ref _gpuGauge);
        ReleaseGauge(ref _diskGauge);
    }

    private static void ReleaseGauge(ref GaugeRefs? refs) => refs = null;

    private static void SetOverviewTextIfChanged(TextBlock block, string value)
    {
        if (!string.Equals(block.Text, value, StringComparison.Ordinal))
            block.Text = value;
    }

    private static void SetOverviewWidthIfChanged(FrameworkElement element, double value)
    {
        if (Math.Abs(element.Width - value) >= 0.1)
            element.Width = value;
    }
}
