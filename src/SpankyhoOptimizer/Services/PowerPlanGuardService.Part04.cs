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

    // File.Exists is false for a dangling link and a linked directory moves the
    // whole trust argument elsewhere, so check the directory, the file
    // attributes and the link target before any SYSTEM task may use the path.
    internal static void EnsureGuardHostPathSafe(string host)
    {
        FileAttributes dirAttributes;
        FileAttributes hostAttributes;
        try
        {
            string directory = Path.GetDirectoryName(host)
                ?? throw new InvalidOperationException("Power Plan guard host nemá platnou cestu.");
            hostAttributes = File.GetAttributes(host);
            dirAttributes = File.GetAttributes(directory);
        }
        catch (IOException)
        {
            throw new InvalidOperationException(
                "Power Plan guard host není běžný soubor; operace bylo zablokována.");
        }
        bool hasLinkTarget = new FileInfo(host).LinkTarget is not null;
        if (RustNativeCore.TryValidateGuardHostAttributes(
                (uint)dirAttributes, (uint)hostAttributes, hasLinkTarget, out int verdict))
        {
            if (verdict == RustNativeCore.PpgHostAttrDirReparse)
                throw new InvalidOperationException(
                    "Power Plan guard složka je přesměrovaná; operace bylo zablokována.");
            if (verdict == RustNativeCore.PpgHostAttrHostReparseOrDir)
                throw new InvalidOperationException(
                    "Power Plan guard host je přesměrovaný nebo je to adresář; operace bylo zablokována.");
            return;
        }
        if ((dirAttributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException(
                "Power Plan guard složka je přesměrovaná; operace bylo zablokována.");
        if ((hostAttributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
            hasLinkTarget)
            throw new InvalidOperationException(
                "Power Plan guard host je přesměrovaný nebo je to adresář; operace bylo zablokována.");
    }

    // The guard used to be a CMD file staged into ProgramData. Nothing may write
    // it any more, but an upgrade can leave the old copy behind, and it stayed
    // executable by SYSTEM as long as its task existed. Delete leftovers only.
    internal static void RemoveLegacyGuardArtifacts()
    {
        foreach (string path in new[]
                 {
                     LegacyGuardScriptPath,
                     LegacyPowerShellGuardScriptPath
                 })
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                LogService.Error("power", "Power plan guard cleanup of legacy artifact failed", ex);
            }
        }
    }

    public static async Task EnsureAsync(string guid, CancellationToken token = default)
    {
        if (!Guid.TryParse(guid, out var parsed))
            throw new ArgumentException("Power plan GUID není platný.", nameof(guid));

        string normalized = parsed.ToString("D");
        // /Create /F can overwrite a same-named task owned by somebody else.
        // Check BOTH existing definitions before submitting either potentially
        // destructive schtasks operation. One connection answers the pair; the
        // re-checks below stay single so each one remains as close as possible to
        // the /F it protects.
        string?[] existingXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXmlBatch([TaskName, BootTaskName]), token)
            .ConfigureAwait(false);
        EnsureGuardTasksMayBeReplaced(existingXml[0], existingXml[1]);

        // Nothing is staged any more: the task executes the installed host, so the
        // binary must already be trustworthy before either /F is submitted.
        EnsureGuardHostMayBeRun();

        // Re-check each name just before /F, narrowing the replacement race.
        // schtasks /Create /F itself is not transactional with this COM read.
        string? latestLogonXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXml(TaskName), token).ConfigureAwait(false);
        EnsureGuardTasksMayBeReplaced(latestLogonXml, null);
        token.ThrowIfCancellationRequested();
        EnsureGuardHostMayBeRun();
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

    // Running a scheduled task is privileged too. Authorize and run the
    // SAME IRegisteredTask COM handle, not a name subsequently re-resolved
    // by schtasks /Run. The Scheduler service still owns concurrent state.
    internal static void EnsureGuardTaskMayBeRun(string? logonXml, string expectedGuid)
    {
        if (!TaskXmlMatches(logonXml, expectedGuid))
            throw new InvalidOperationException(
                "Power Plan guard má cizí, chybějící nebo neočekávanou definici úlohy; spuštění bylo zablokováno.");
    }

    // An old OK line is not proof that THIS Run has completed. Snapshot the
    // append-only log boundary before launching the validated COM task.
    // An unavailable log starts at byte zero; other I/O errors fail closed.
    internal static long CaptureGuardStatusCursor()
    {
        try { return new FileInfo(GuardStatusPath).Length; }
        catch (FileNotFoundException) { return 0; }
        catch (DirectoryNotFoundException) { return 0; }
    }

    // The scheduled-task XML alone is not sufficient authorization either: a
    // broken or partial upgrade can leave a task that points at the trusted path
    // but at a host binary which predates the guard flag. Both the path and the
    // binary version are re-checked immediately before any task is run.
}
