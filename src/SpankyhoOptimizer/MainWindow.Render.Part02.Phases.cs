using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    public async Task RunSectionSmokeTestAsyncPhase(System.Diagnostics.Stopwatch wmRead, WindowsModernizerSnapshot wm)
    {
        LogService.Info("WINDOWS_MODERNIZER_READONLY_SMOKE_OK ms=" + wmRead.ElapsedMilliseconds +
            " ui=" + wm.UiBaselineConfigured + " search=" + wm.SearchCleanupConfigured +
            " mtu=" + (wm.ActiveMtu?.ToString() ?? "n/a") +
            " vendor=" + wm.VendorServicesTuned);
        if (wmRead.ElapsedMilliseconds > 100)
            throw new InvalidOperationException("WindowsModernizer snapshot hot-path exceeded 100 ms: " + wmRead.ElapsedMilliseconds + " ms");
        var adaptiveSw = Stopwatch.StartNew();
        AdaptiveScanReport adaptive = await WindowsModernizerService.ScanAdaptiveSystemAsync();
        adaptiveSw.Stop();
        if (adaptive.Total <= 0)
            throw new InvalidOperationException("Adaptive Windows scan returned no findings.");
        LogService.Info("WINDOWS_MODERNIZER_ADAPTIVE_SCAN_SMOKE_OK ms=" + adaptiveSw.ElapsedMilliseconds +
            " total=" + adaptive.Total + " needed=" + adaptive.Needed + " ok=" + adaptive.AlreadyOptimal +
            " manual=" + adaptive.ManualReview + " na=" + adaptive.NotApplicable);
        if (adaptiveSw.ElapsedMilliseconds > 5000)
            throw new InvalidOperationException("Adaptive Windows scan exceeded 5000 ms: " + adaptiveSw.ElapsedMilliseconds + " ms");
        LogService.Info("SECTION_SMOKE_OK");
    }
}
