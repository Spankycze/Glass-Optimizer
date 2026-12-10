using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{

    private async Task<bool> BuildSectionDispatchPhase1Async(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (key == "overview")
        {
            await BuildOverviewDashboardAsync(token);
            return true;
        }
        if (key == "power")
        {
            await BuildPowerPlanAsync(token);
            return true;
        }
        if (key == "debloat")
        {
            _debloatActionToken = token;
            if (TryAttachDebloatPageCache()) return true;
            await BuildDebloatPageAsync(token);
            ThrowIfNavigationStale(generation, token);
            CaptureDebloatPageCache();
            return true;
        }
        if (key == "fixer")
        {
            await BuildFixerPageAsync(token);
            return true;
        }
        if (key == "restore")
        {
            await BuildRestorePageAsync(token);
            return true;
        }
        if (key == "logs")
        {
            BuildLogsPageAsync(token);
            return true;
        }
        if (key == "extensions")
        {
            await BuildExtensionsPageAsync(token);
            return true;
        }
        if (key == "spicetify")
        {
            await BuildSpicetifyPageAsync(token);
            return true;
        }
        if (key == "themes")
        {
            if (!TryAttachThemesPageCache())
            {
                BuildThemesPage();
                CaptureThemesPageCache();
            }
            return true;
        }
        return false;
    }

    private async Task<bool> BuildSectionDispatchPhase2Async(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (key == "powershell")
        {
            await BuildPowerShellPageAsync(token);
            return true;
        }
        if (key == "cursor")
        {
            BuildCursorPage();
            return true;
        }
        if (key == "settings")
        {
            BuildSettingsPage();
            return true;
        }
        if (key == "startup")
        {
            var startupNavPerf = Stopwatch.StartNew();
            if (TryAttachStartupPageCache())
            {
                if (startupNavPerf.ElapsedMilliseconds >= 8)
                    LogService.Info("performance", $"STARTUP_NAV_PHASE cacheHit=true totalMs={startupNavPerf.ElapsedMilliseconds}");
                return true;
            }
            long cacheMs = startupNavPerf.ElapsedMilliseconds;
            await BuildStartupManagerAsync(token);
            ThrowIfNavigationStale(generation, token);
            long managerMs = startupNavPerf.ElapsedMilliseconds - cacheMs;
            int startupGeneration = generation;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || startupGeneration != _navigationGeneration || _section != "startup") return;
                BuildWindowsModernizerStartupPanel(token);
                CaptureStartupPageCache();
            });
            long modernizerMs = startupNavPerf.ElapsedMilliseconds - cacheMs - managerMs;
            CaptureStartupPageCache();
            long captureMs = startupNavPerf.ElapsedMilliseconds - cacheMs - managerMs - modernizerMs;
            if (startupNavPerf.ElapsedMilliseconds >= 10)
                LogService.Info("performance", $"STARTUP_NAV_PHASE cacheHit=false cacheMs={cacheMs} managerMs={managerMs} modernizerMs={modernizerMs} captureMs={captureMs} totalMs={startupNavPerf.ElapsedMilliseconds}");
            return true;
        }
        return false;
    }

    private async Task<bool> BuildSectionDispatchPhase3Async(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (key == "usb")
        {
            await BuildUsbToolsAsync(token);
            return true;
        }
        if (key == "lianli")
        {
            if (TryAttachLianLiPageCache(token, generation))
                return true;
            await BuildLianLiPageAsync(token);
            return true;
        }
        if (key == "activity")
        {
            BuildActivityPage();
            return true;
        }
        return await BuildSectionDispatchPhase3AsyncPhase(key, token, generation);
    }

}
