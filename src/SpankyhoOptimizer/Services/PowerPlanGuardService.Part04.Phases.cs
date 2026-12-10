using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanGuardService
{

    public static async Task EnsureAsyncPhase(CancellationToken token, string normalized)
    {
        var logonCreate = await ProcessRunner.RunAsync(
            "schtasks.exe",
            BuildCreateArguments(normalized, boot: false),
            TimeSpan.FromSeconds(20),
            token).ConfigureAwait(false);
        if (!logonCreate.Success)
            throw new InvalidOperationException("Nelze vytvořit Power Plan Logon guard: " + (logonCreate.StdErr + logonCreate.StdOut).Trim());

        string? latestBootXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXml(BootTaskName), token).ConfigureAwait(false);
        EnsureGuardTasksMayBeReplaced(null, latestBootXml);
        token.ThrowIfCancellationRequested();
        EnsureGuardHostMayBeRun();
        var bootCreate = await ProcessRunner.RunAsync(
            "schtasks.exe",
            BuildCreateArguments(normalized, boot: true),
            TimeSpan.FromSeconds(20),
            token).ConfigureAwait(false);
        if (!bootCreate.Success)
            throw new InvalidOperationException("Nelze vytvořit Power Plan Boot guard: " + (bootCreate.StdErr + bootCreate.StdOut).Trim());

        string?[] registeredXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXmlBatch([TaskName, BootTaskName]), token)
            .ConfigureAwait(false);
        if (!GuardTaskDefinitionMatches(registeredXml[0], normalized, boot: false) ||
            !GuardTaskDefinitionMatches(registeredXml[1], normalized, boot: true))
            throw new InvalidOperationException(
                "Power Plan guard nebyl po registraci ověřen: akce, SYSTEM účet, zvýšená oprávnění nebo Boot/Logon trigger neodpovídají.");

        LogService.Info("power", $"Power plan guard configured guid={normalized} triggers=ONSTART+ONLOGON delays=15s/30s criticalNever=4");
        // An upgrade used to leave the staged CMD beside the newly registered
        // task. Nothing executes it any more, so drop it once both tasks verify.
        RemoveLegacyGuardArtifacts();
    }
}
