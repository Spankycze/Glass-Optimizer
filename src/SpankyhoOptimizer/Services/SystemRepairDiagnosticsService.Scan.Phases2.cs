using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{

    internal static async Task<IReadOnlyList<RepairDiagnostic>> ScanLocalAsyncPhase(CancellationToken token, System.Diagnostics.Stopwatch sw, Task<RepairDiagnostic> service, Task<RepairDiagnostic> store, Task<RepairDiagnostic> explorer)
    {
        Task<RepairDiagnostic> network = Task.Run(() => CheckNetworkAsync(token), token);
        Task<RepairDiagnostic> drift = Task.Run(() => CheckBadTweaksAsync(token), token);
        var gameBar = CheckGameBar();
        Task<RepairDiagnostic> graphics = CheckNvidiaAsync(token);
        double dispatchMs = sw.Elapsed.TotalMilliseconds;
        RepairDiagnostic[] completed = await Task.WhenAll(
            service, store, explorer, network, drift, graphics).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        // Preserve the display order while using the awaited results directly.
        // Consume the values returned by the completed aggregate, without synchronous accessors.
        var result = new[]
        {
            completed[0], completed[1], completed[2], completed[3],
            completed[4], gameBar, completed[5]
        };
        LogService.Info("performance", "REPAIR_SCAN_PARALLEL ms=" +
            sw.ElapsedMilliseconds + $" dispatchMs={dispatchMs:F2} areas=" + result.Length);
        return result;
    }
}
