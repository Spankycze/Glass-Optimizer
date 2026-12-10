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
            void Add(string id, string area, string title, string detail, AdaptiveTweakState state, bool safe = false, AdaptiveImpact impact = AdaptiveImpact.Low) =>
                findings.Add(new(id, area, title, detail, state, safe && state == AdaptiveTweakState.Needed, impact));

            token.ThrowIfCancellationRequested();
            WindowsModernizerSnapshot s = ReadSnapshot();
            var proc = await CaptureProcessUsageAsync(token).ConfigureAwait(false);

            Add("ui.baseline", "UI / Explorer", "Windows UI / Explorer baseline",
                s.UiBaselineConfigured ? "Explorer, Taskbar, thumbnails, animations a DWM baseline už odpovídají cíli." : "Windows UI/Explorer baseline má odchylky.",
                s.UiBaselineConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);
            Add("ui.search", "UI / Explorer", "Windows Search cleanup",
                s.SearchCleanupConfigured ? "Search web/cloud/feed/location je už vyčištěný." : "Search obsahuje web/cloud/feed/location prvky.",
                s.SearchCleanupConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
            Add("ui.filedialogs", "UI / Explorer", "Open / Save quick places",
                s.FileDialogProfileConfigured ? "File-dialog quick places už odpovídají profilu." : "File-dialog quick places nejsou nastavené.",
                s.FileDialogProfileConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);

            foreach (var kv in ContextMenuService.ReadOurEntryStates())
            {
                bool desired = kv.Key is "Klasické menu" or "Terminal" or "CMD" or "PowerShell" or "Admin PowerShell" or "Admin Terminal" or "Copy path" or "SHA256" or "New empty file" or "VS Code" or "Advanced startup" or "Restart Explorer" or "Task Manager" or "Device Manager";
                if (!desired) continue;
                Add("context:" + kv.Key, "Context Menu", kv.Key,
                    kv.Value ? "Položka je dostupná." : "Položka z WindowsModernizer profilu chybí.",
                    kv.Value ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true);
            }

            var shellCounts = ReadShellHandlerCounts();
            int staleShell = shellCounts.Stale;
            Add("shell.stale", "Shell", "Stale shell extensions",
                staleShell == 0 ? "Žádný context-menu handler neodkazuje na chybějící DLL." : $"{staleShell} handlerů odkazuje na chybějící DLL.",
                staleShell == 0 ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.ManualReview,
                false, staleShell == 0 ? AdaptiveImpact.Low : AdaptiveImpact.High);
            int duplicateShell = shellCounts.Duplicates;
            Add("shell.duplicates", "Shell", "Duplicitní shell handlery",
                duplicateShell == 0 ? "Žádné duplicitní CLSID registrace v context-menu roots." : $"{duplicateShell} handler CLSID je registrováno ve více shell roots.",
                duplicateShell == 0 ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.ManualReview,
                false, duplicateShell == 0 ? AdaptiveImpact.Low : AdaptiveImpact.Medium);

            foreach (var run in EnumerateStartupRunEntries())
            {
                token.ThrowIfCancellationRequested();
                string? exe = ExtractExecutablePath(run.Command);
                bool exeMissing = !string.IsNullOrWhiteSpace(exe) && Path.IsPathRooted(exe) && !File.Exists(exe);
                (bool knownSafe, int delay) = ClassifySafeDelayedStartup(run.Name, run.Command);
                bool safe = knownSafe && run.UserScope && !exeMissing;
                string runtime = ProcessUsageForCommand(run.Command, proc);
                if (exeMissing)
                {
                    Add("startup.stale:" + run.Name, "Startup", run.Name,
                        $"Stale {(run.UserScope ? "HKCU" : "HKLM")} Run entry — executable chybí: {exe}",
                        AdaptiveTweakState.ManualReview, false, AdaptiveImpact.High);
                }
                else
                {
                    Add("startup.run:" + run.Name, "Startup", run.Name,
                        safe ? $"Bezpečný delayed startup {delay} s • {runtime} • {run.Command}" :
                               $"{(run.UserScope ? "HKCU" : "HKLM")} startup • {runtime} • {run.Command}",
                        safe ? AdaptiveTweakState.Needed : AdaptiveTweakState.ManualReview, safe,
                        safe ? AdaptiveImpact.Medium : AdaptiveImpact.Low);
                }
            }
            foreach (string startupItem in EnumerateStartupFolderItems())
                Add("startup.folder:" + startupItem, "Startup", startupItem, "Položka ve Startup folderu — ruční kontrola.", AdaptiveTweakState.ManualReview);
            Add("startup.delay", "Startup", "Windows startup delay",
                s.StartupDelayOff ? "StartupDelayInMSec už je 0 ms." : "Windows stále používá startup delay.",
                s.StartupDelayOff ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);

            IReadOnlyList<TaskInfo> tasks;
            // Adaptive scan only needs task identity/enabled state here. Avoid the expensive
            // full COM inventory (XML/startup-trigger parsing); dead-target verification below
            // already reads the task file only for non-Microsoft enabled tasks.
            tasks = await new TaskSchedulerService().GetBasicAsync(false, token).ConfigureAwait(false);
            foreach (TaskInfo task in tasks.Where(t => t.Enabled))
            {
                token.ThrowIfCancellationRequested();
                bool microsoft = task.Path.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase);
                bool dead = !microsoft && TaskExecutableMissing(task.Path);
                if (dead)
                {
                    bool knownAsus = task.Name.Equals("P508PowerAgent_sdk", StringComparison.OrdinalIgnoreCase);
                    Add(knownAsus ? "task.asus-p508" : "task.dead:" + task.Path,
                        "Task Scheduler", task.Name,
                        "Scheduled task odkazuje na chybějící executable.",
                        knownAsus ? AdaptiveTweakState.Needed : AdaptiveTweakState.ManualReview,
                        knownAsus, AdaptiveImpact.High);
                }
                else if (task.Name.Equals("StartAllBack Update", StringComparison.OrdinalIgnoreCase))
                    Add("task.startallback-update", "Task Scheduler", task.Name, "Updater task je zapnutý.", AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
                else if (!microsoft && task.StartupTrigger &&
                         !task.Name.StartsWith("WindowsModernizer", StringComparison.OrdinalIgnoreCase) &&
                         !task.Name.StartsWith("Spankyho Optimizer", StringComparison.OrdinalIgnoreCase))
                    Add("task.review:" + task.Path, "Task Scheduler", task.Name,
                        "Third-party startup scheduled task.", AdaptiveTweakState.ManualReview, false, AdaptiveImpact.Low);
            }

            Add("system.maintenance", "System Tweaks", "Windows Maintenance / LLTDIO",
                $"Maintenance={(s.MaintenanceEnabled ? "ON" : "OFF")} • LLTDIO={(s.LltdioManual ? "Manual" : "jinak")}",
                s.MaintenanceEnabled && s.LltdioManual ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);

            foreach (string name in GetVendorServiceNames())
            {
                string mode = QueryServiceStartMode(name);
                Add("vendor.service:" + name, "Services", name, $"Startup type: {mode}",
                    mode == "DEMAND_START" ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);
            }
            if (s.ArmouryDownloadPresent)
                Add("vendor.armoury-download", "Services", "ArmouryCrateDownloadTool",
                    s.ArmouryDownloadDisabled ? "Service je Disabled." : "Service je aktivní nebo Manual.",
                    s.ArmouryDownloadDisabled ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);

            foreach (var svc in EnumerateThirdPartyAutoServices())
            {
                if (IsVendorServiceName(svc.Name) || svc.Name.Equals("ArmouryCrateService", StringComparison.OrdinalIgnoreCase) ||
                    svc.Name.Equals("NvContainerLocalSystem", StringComparison.OrdinalIgnoreCase) ||
                    svc.Name.Equals("NVDisplay.ContainerLocalSystem", StringComparison.OrdinalIgnoreCase))
                    continue;

                string? exe = ExtractExecutablePath(svc.ImagePath);
                bool missing = !string.IsNullOrWhiteSpace(exe) && Path.IsPathRooted(exe) && !File.Exists(exe);
                string runtime = ProcessUsageForCommand(svc.ImagePath, proc);
                Add("service.review:" + svc.Name, "Services", svc.Name,
                    missing
                        ? $"Stale Auto service — executable chybí: {exe}"
                        : $"Third-party Auto service • {runtime} • {svc.ImagePath}",
                    AdaptiveTweakState.ManualReview, false,
                    missing ? AdaptiveImpact.High : AdaptiveImpact.Low);
            }

            Add("network.rss-mtu", "Internet / Síť", "MTU / RSS override stav",
                $"Aktivní MTU={s.ActiveMtu?.ToString() ?? "N/A"} • RSS overrides={(s.RssOverridesPresent ? "nalezené" : "ne")}",
                s.RssOverridesPresent ? AdaptiveTweakState.Needed : AdaptiveTweakState.AlreadyOptimal, s.RssOverridesPresent, AdaptiveImpact.Medium);

            int fixedDrives = RustNativeCore.TryGetFixedDriveRoots()?.Count ?? 0;
            Add("storage.analyze", "Storage", "Storage analyze / reliability", fixedDrives > 0 ? $"{fixedDrives} fixed drive(s) lze analyzovat." : "Žádný fixed drive.", fixedDrives > 0 ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.NotApplicable);
            Add("storage.retrim", "Storage", "SSD/NVMe Retrim", fixedDrives > 0 ? "Retrim je dostupný jako ruční maintenance akce." : "Žádný fixed drive.", fixedDrives > 0 ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.NotApplicable);

            long crashDumpBytes = DirectorySizeSafe(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"), 20000);
            Add("cleanup.crashdumps", "Cleaner", "Crash dumps",
                crashDumpBytes > 0 ? $"CrashDumps používají {crashDumpBytes / 1048576d:0.0} MB." : "CrashDumps jsou prázdné nebo neexistují.",
                crashDumpBytes >= 100 * 1048576L ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.AlreadyOptimal);

            Add("audit.postlogin", "Diagnostics", "60s post-login audit", "CPU/RAM startup sampler je dostupný na vyžádání.", AdaptiveTweakState.ManualReview);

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
