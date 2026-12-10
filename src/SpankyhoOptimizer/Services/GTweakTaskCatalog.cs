using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakTaskCatalog
{
    public static IEnumerable<TweakDefinition> TaskTweaks()
    {
        return TaskTweaksPhase();
    }
    private static TweakDefinition Group(string id, string name, string group,
        Func<TaskInfo, bool> match, TweakRisk risk, string warning)
    {
        return TweakFactory.Command(id, "components", group, name,
            "GTweak-compatible scheduled task group using the existing Task Scheduler COM backend.",
            async ct =>
            {
                var items = (await new TaskSchedulerService().GetBasicAsync(false, ct)).Where(match).ToArray();
                return items.Length > 0 && items.All(x => !x.Enabled);
            },
            async (on, ct) =>
            {
                var scheduler = new TaskSchedulerService();
                // Detection already keeps a fresh basic inventory; do not force another COM scan
                // immediately before mutation unless the cache is actually stale/missing.
                var items = (await scheduler.GetBasicAsync(false, ct)).Where(match).ToArray();
                if (items.Length == 0) throw new PlatformNotSupportedException($"Scheduled task group '{name}' není v systému přítomná.");
                var errors = await scheduler.SetEnabledBatchAsync(items.Select(x => (x.Path, !on)).ToArray(), ct);
                if (errors.Length > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Take(8)));
                // Successful batch mutation already merges the verified state into both caches.
                // Read from that fresh cache instead of paying for a second full COM enumeration.
                var readback = (await scheduler.GetBasicAsync(false, ct)).Where(match).ToArray();
                bool expectedEnabled = !on;
                if (readback.Length == 0 || readback.Any(x => x.Enabled != expectedEnabled))
                    throw new InvalidOperationException($"Read-back task skupiny '{name}' nepotvrdil požadovaný stav.");
            },
            recommended: false, risk, restart: false, impact: risk == TweakRisk.Advanced ? "Střední" : "Nízký",
            warning: warning, lazyDetect: true);
    }

    private static bool Eq(TaskInfo task, string path) => task.Path.Equals(path, StringComparison.OrdinalIgnoreCase);

    private static readonly string[] OfficeTelemetryPaths =
    {
        @"\Microsoft\Office\Office ClickToRun Service Monitor",
        @"\Microsoft\Office\OfficeTelemetry\AgentFallBack2016",
        @"\Microsoft\Office\OfficeTelemetry\OfficeTelemetryAgentLogOn2016",
        @"\Microsoft\Office\OfficeTelemetryAgentFallBack2016",
        @"\Microsoft\Office\OfficeTelemetryAgentLogOn2016",
        @"\Microsoft\Office\OfficeTelemetryAgentFallBack",
        @"\Microsoft\Office\OfficeTelemetryAgentLogOn",
        @"\Microsoft\Office\Office 15 Subscription Heartbeat"
    };
    private static readonly string[] NvidiaPaths =
    {
        @"\NvTmRepOnLogon_{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}",
        @"\NvTmRep_{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}",
        @"\NvTmMon_{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}"
    };

    private static readonly string[] XboxPaths =
    {
        @"\Microsoft\XblGameSave\XblGameSaveTask",
        @"\Microsoft\XblGameSave\XblGameSaveTaskLogon",
        @"\Microsoft\Xbox\XblGameSaveTask",
        @"\Microsoft\Xbox\Maintenance\MaintenanceTask",
        @"\Microsoft\Xbox\XGamingServices\GameServicesTask"
    };

    private static readonly string[] PrintPaths =
    {
        @"\Microsoft\Windows\Printing\EduPrintProv",
        @"\Microsoft\Windows\Printing\PrinterCleanupTask",
        @"\Microsoft\Windows\Printing\PrintJobCleanupTask"
    };
    private static readonly string[] MemoryDiagnosticPaths =
    {
        @"\Microsoft\Windows\MemoryDiagnostic\ProcessMemoryDiagnosticEvents",
        @"\Microsoft\Windows\MemoryDiagnostic\RunFullMemoryDiagnostic"
    };

    private static readonly string[] DefenderPaths =
    {
        @"\Microsoft\Windows\ExploitGuard\ExploitGuard MDM policy Refresh",
        @"\Microsoft\Windows\Windows Defender\Windows Defender Cache Maintenance",
        @"\Microsoft\Windows\Windows Defender\Windows Defender Cleanup",
        @"\Microsoft\Windows\Windows Defender\Windows Defender Scheduled Scan",
        @"\Microsoft\Windows\Windows Defender\Windows Defender Verification"
    };

}
