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

    private static void CheckModernizerServiceCasesPhase(List<AdaptiveTweakFinding> findings, WindowsModernizerSnapshot s, Dictionary<string, ProcessUsage> proc)
    {
            foreach (var svc in EnumerateThirdPartyAutoServices())
            {
        if (IsVendorServiceName(svc.Name) || svc.Name.Equals("ArmouryCrateService", StringComparison.OrdinalIgnoreCase) ||
            svc.Name.Equals("NvContainerLocalSystem", StringComparison.OrdinalIgnoreCase) ||
            svc.Name.Equals("NVDisplay.ContainerLocalSystem", StringComparison.OrdinalIgnoreCase))
            continue;

        string? exe = ExtractExecutablePath(svc.ImagePath);
        bool missing = !string.IsNullOrWhiteSpace(exe) && Path.IsPathRooted(exe) && !File.Exists(exe);
        string runtime = ProcessUsageForCommand(svc.ImagePath, proc);
        ModernizerAdd(findings, "service.review:" + svc.Name, "Services", svc.Name,
            missing
                ? $"Stale Auto service — executable chybí: {exe}"
                : $"Third-party Auto service • {runtime} • {svc.ImagePath}",
            AdaptiveTweakState.ManualReview, false,
            missing ? AdaptiveImpact.High : AdaptiveImpact.Low);
            }

            ModernizerAdd(findings, "network.rss-mtu", "Internet / Síť", "MTU / RSS override stav",
        $"Aktivní MTU={s.ActiveMtu?.ToString() ?? "N/A"} • RSS overrides={(s.RssOverridesPresent ? "nalezené" : "ne")}",
        s.RssOverridesPresent ? AdaptiveTweakState.Needed : AdaptiveTweakState.AlreadyOptimal, s.RssOverridesPresent, AdaptiveImpact.Medium);

            int fixedDrives = RustNativeCore.TryGetFixedDriveRoots()?.Count ?? 0;
            ModernizerAdd(findings, "storage.analyze", "Storage", "Storage analyze / reliability", fixedDrives > 0 ? $"{fixedDrives} fixed drive(s) lze analyzovat." : "Žádný fixed drive.", fixedDrives > 0 ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.NotApplicable);
            ModernizerAdd(findings, "storage.retrim", "Storage", "SSD/NVMe Retrim", fixedDrives > 0 ? "Retrim je dostupný jako ruční maintenance akce." : "Žádný fixed drive.", fixedDrives > 0 ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.NotApplicable);

            long crashDumpBytes = DirectorySizeSafe(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"), 20000);
            ModernizerAdd(findings, "cleanup.crashdumps", "Cleaner", "Crash dumps",
        crashDumpBytes > 0 ? $"CrashDumps používají {crashDumpBytes / 1048576d:0.0} MB." : "CrashDumps jsou prázdné nebo neexistují.",
        crashDumpBytes >= 100 * 1048576L ? AdaptiveTweakState.ManualReview : AdaptiveTweakState.AlreadyOptimal);

            ModernizerAdd(findings, "audit.postlogin", "Diagnostics", "60s post-login audit", "CPU/RAM startup sampler je dostupný na vyžádání.", AdaptiveTweakState.ManualReview);
    }
}
