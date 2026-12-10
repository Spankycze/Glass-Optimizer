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

    private static void ModernizerAdd(List<AdaptiveTweakFinding> findings, string id, string area, string title, string detail, AdaptiveTweakState state, bool safe = false, AdaptiveImpact impact = AdaptiveImpact.Low)
    {
        findings.Add(new(id, area, title, detail, state, safe && state == AdaptiveTweakState.Needed, impact));
    }

    private static async Task<(WindowsModernizerSnapshot S, Dictionary<string, ProcessUsage> Proc)> CaptureModernizerUiSnapshotAsync(List<AdaptiveTweakFinding> findings, CancellationToken token)
    {
    token.ThrowIfCancellationRequested();
    WindowsModernizerSnapshot s = ReadSnapshot();
    var proc = await CaptureProcessUsageAsync(token).ConfigureAwait(false);

    ModernizerAdd(findings, "ui.baseline", "UI / Explorer", "Windows UI / Explorer baseline",
        s.UiBaselineConfigured ? "Explorer, Taskbar, thumbnails, animations a DWM baseline už odpovídají cíli." : "Windows UI/Explorer baseline má odchylky.",
        s.UiBaselineConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);
    ModernizerAdd(findings, "ui.search", "UI / Explorer", "Windows Search cleanup",
        s.SearchCleanupConfigured ? "Search web/cloud/feed/location je už vyčištěný." : "Search obsahuje web/cloud/feed/location prvky.",
        s.SearchCleanupConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
    ModernizerAdd(findings, "ui.filedialogs", "UI / Explorer", "Open / Save quick places",
        s.FileDialogProfileConfigured ? "File-dialog quick places už odpovídají profilu." : "File-dialog quick places nejsou nastavené.",
        s.FileDialogProfileConfigured ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
        return (s, proc);
    }

    private static void CheckModernizerContextMenuCases(List<AdaptiveTweakFinding> findings)
    {
    foreach (var kv in ContextMenuService.ReadOurEntryStates())
    {
        bool desired = kv.Key is "Klasické menu" or "Terminal" or "CMD" or "PowerShell" or "Admin PowerShell" or "Admin Terminal" or "Copy path" or "SHA256" or "New empty file" or "VS Code" or "Advanced startup" or "Restart Explorer" or "Task Manager" or "Device Manager";
        if (!desired) continue;
        ModernizerAdd(findings, "context:" + kv.Key, "Context Menu", kv.Key,
            kv.Value ? "Položka je dostupná." : "Položka z WindowsModernizer profilu chybí.",
            kv.Value ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true);
    }

    var shellCounts = ReadShellHandlerCounts();
    int staleShell = shellCounts.Stale;
    ModernizerAdd(findings, "shell.stale", "Shell", "Stale shell extensions",
        staleShell == 0 ? "Žádný context-menu handler neodkazuje na chybějící DLL." : $"{staleShell} handlerů odkazuje na chybějící DLL.",
        staleShell == 0 ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.ManualReview,
        false, staleShell == 0 ? AdaptiveImpact.Low : AdaptiveImpact.High);
    int duplicateShell = shellCounts.Duplicates;
    ModernizerAdd(findings, "shell.duplicates", "Shell", "Duplicitní shell handlery",
        duplicateShell == 0 ? "Žádné duplicitní CLSID registrace v context-menu roots." : $"{duplicateShell} handler CLSID je registrováno ve více shell roots.",
        duplicateShell == 0 ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.ManualReview,
        false, duplicateShell == 0 ? AdaptiveImpact.Low : AdaptiveImpact.Medium);
    }

    private static async Task CheckModernizerStartupCasesAsync(List<AdaptiveTweakFinding> findings, WindowsModernizerSnapshot s, Dictionary<string, ProcessUsage> proc, CancellationToken token)
    {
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
            ModernizerAdd(findings, "startup.stale:" + run.Name, "Startup", run.Name,
                $"Stale {(run.UserScope ? "HKCU" : "HKLM")} Run entry — executable chybí: {exe}",
                AdaptiveTweakState.ManualReview, false, AdaptiveImpact.High);
        }
        else
        {
            ModernizerAdd(findings, "startup.run:" + run.Name, "Startup", run.Name,
                safe ? $"Bezpečný delayed startup {delay} s • {runtime} • {run.Command}" :
                       $"{(run.UserScope ? "HKCU" : "HKLM")} startup • {runtime} • {run.Command}",
                safe ? AdaptiveTweakState.Needed : AdaptiveTweakState.ManualReview, safe,
                safe ? AdaptiveImpact.Medium : AdaptiveImpact.Low);
        }
    }
    foreach (string startupItem in EnumerateStartupFolderItems())
        ModernizerAdd(findings, "startup.folder:" + startupItem, "Startup", startupItem, "Položka ve Startup folderu — ruční kontrola.", AdaptiveTweakState.ManualReview);
    ModernizerAdd(findings, "startup.delay", "Startup", "Windows startup delay",
        s.StartupDelayOff ? "StartupDelayInMSec už je 0 ms." : "Windows stále používá startup delay.",
        s.StartupDelayOff ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);

    }

    private static async Task CheckModernizerTaskCases(List<AdaptiveTweakFinding> findings, WindowsModernizerSnapshot s, CancellationToken token)
    {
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
            ModernizerAdd(findings, knownAsus ? "task.asus-p508" : "task.dead:" + task.Path,
                "Task Scheduler", task.Name,
                "Scheduled task odkazuje na chybějící executable.",
                knownAsus ? AdaptiveTweakState.Needed : AdaptiveTweakState.ManualReview,
                knownAsus, AdaptiveImpact.High);
        }
        else if (task.Name.Equals("StartAllBack Update", StringComparison.OrdinalIgnoreCase))
            ModernizerAdd(findings, "task.startallback-update", "Task Scheduler", task.Name, "Updater task je zapnutý.", AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
        else if (!microsoft && task.StartupTrigger &&
                 !task.Name.StartsWith("WindowsModernizer", StringComparison.OrdinalIgnoreCase) &&
                 !task.Name.StartsWith("Spankyho Optimizer", StringComparison.OrdinalIgnoreCase))
            ModernizerAdd(findings, "task.review:" + task.Path, "Task Scheduler", task.Name,
                "Third-party startup scheduled task.", AdaptiveTweakState.ManualReview, false, AdaptiveImpact.Low);
            }

        ModernizerAdd(findings, "system.maintenance", "System Tweaks", "Windows Maintenance / LLTDIO",
            $"Maintenance={(s.MaintenanceEnabled ? "ON" : "OFF")} • LLTDIO={(s.LltdioManual ? "Manual" : "jinak")}",
            s.MaintenanceEnabled && s.LltdioManual ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Low);
    }

    private static void CheckModernizerServiceCases(List<AdaptiveTweakFinding> findings, WindowsModernizerSnapshot s, Dictionary<string, ProcessUsage> proc)
    {
            foreach (string name in GetVendorServiceNames())
            {
        string mode = QueryServiceStartMode(name);
        ModernizerAdd(findings, "vendor.service:" + name, "Services", name, $"Startup type: {mode}",
            mode == "DEMAND_START" ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);
            }
            if (s.ArmouryDownloadPresent)
        ModernizerAdd(findings, "vendor.armoury-download", "Services", "ArmouryCrateDownloadTool",
            s.ArmouryDownloadDisabled ? "Service je Disabled." : "Service je aktivní nebo Manual.",
            s.ArmouryDownloadDisabled ? AdaptiveTweakState.AlreadyOptimal : AdaptiveTweakState.Needed, true, AdaptiveImpact.Medium);

            CheckModernizerServiceCasesPhase(findings, s, proc);
    }
}