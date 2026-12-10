using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{
    private static readonly string[] RssOverrideNames = { "*RssBaseProcGroup", "*RssBaseProcNumber", "*RSSMaxProcGroup", "*RssMaxProcNumber" };
    private static readonly string BackupFile = Path.Combine(LogService.Root, "windows-modernizer-backup.json");
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private static readonly object Gate = new();
    private static AdaptiveScanReport? _adaptiveCache;
    private static DateTime _adaptiveCacheUtc;
    private static readonly TimeSpan AdaptiveCacheTtl = TimeSpan.FromSeconds(20);
    private static bool ShouldBrokerPrivilegedMutation =>
        !WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator();


    public static async Task<AdaptiveScanReport> ScanAdaptiveSystemAsync(CancellationToken token = default, bool forceRefresh = false)
    {
        lock (Gate)
        {
            if (!forceRefresh && _adaptiveCache != null && DateTime.UtcNow - _adaptiveCacheUtc < AdaptiveCacheTtl)
                return _adaptiveCache;
        }

        AdaptiveScanReport report = await Task.Run(async () =>
        {
            var findings = new List<AdaptiveTweakFinding>();
            var (s, proc) = await CaptureModernizerUiSnapshotAsync(findings, token);
            CheckModernizerContextMenuCases(findings);
            await CheckModernizerStartupCasesAsync(findings, s, proc, token);
            await CheckModernizerTaskCases(findings, s, token);
            CheckModernizerServiceCases(findings, s, proc);
            return new AdaptiveScanReport(findings,
                findings.Count(x => x.State == AdaptiveTweakState.Needed),
                findings.Count(x => x.State == AdaptiveTweakState.AlreadyOptimal),
                findings.Count(x => x.State == AdaptiveTweakState.NotApplicable),
                findings.Count(x => x.State == AdaptiveTweakState.ManualReview));
        }, token).ConfigureAwait(false);

        lock (Gate)
        {
            _adaptiveCache = report;
            _adaptiveCacheUtc = DateTime.UtcNow;
        }
        return report;
    }


    private sealed record ProcessUsage(int Count, long PrivateBytes, double CpuSeconds)
    {
        public string Summary => $"{Count} proc • {PrivateBytes / 1048576d:0} MB private • {CpuSeconds:0.00}s CPU/250ms";
    }


}
