using System;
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
    // Synthetic smoke for the migration gate: the retired script task must be
    // takeover-able and must keep pointing at its plan, yet it must never read as
    // the current guard or earn a LocalSystem run. No COM, task or file access.
    internal static bool RunGuardLegacyMigration203Smoke()
    {
        const string legacyGuid = "11111111-2222-3333-4444-555555555555";
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        string TaskFor(string command, string arguments) => new XElement("Task",
            new XElement("Actions",
                new XElement("Exec",
                    new XElement("Command", command),
                    new XElement("Arguments", arguments))))
            .ToString(SaveOptions.DisableFormatting);
        // Each profile value twice, decimal then eight hex digits: exactly what the
        // retired generator emitted. CMD wraps the whole command line in one more
        // pair of quotes, so the stored spelling opens with "" and closes with ".
        string payload = "\"" + LegacyGuardScriptPath + "\" " + legacyGuid +
            " 20 00000014 100 00000064 10 0000000a 8 00000008 15 0000000f";
        string quotedXml = TaskFor(cmd, "/D /S /C \"" + payload + "\"");
        string plainXml = TaskFor(cmd, "/D /S /C " + payload);
        string foldedXml = TaskFor(cmd, "/d /s /c \"" + payload + "\"");
        if (!IsGuardTaskMigratable(quotedXml) || !IsGuardTaskMigratable(plainXml) ||
            !IsGuardTaskMigratable(foldedXml))
            return false;
        // Takeover rights, and the plan it protects stays identified...
        EnsureGuardTasksMayBeReplaced(quotedXml, plainXml);
        EnsureGuardTasksMayBeDeleted(quotedXml, null);
        if (!TryReadGuardTaskGuidAnyGeneration(foldedXml, out string readGuid) ||
            !string.Equals(readGuid, legacyGuid, StringComparison.Ordinal) ||
            ResolveConsistentGuardTaskGuid(quotedXml, plainXml) != legacyGuid)
            return false;
        // ...but never the current-generation answers: no run authorization and no
        // claim that the guard in place is ours.
        if (IsOwnedGuardTaskXml(quotedXml) || IsOwnedGuardTaskXml(foldedXml) ||
            TaskXmlMatches(foldedXml, legacyGuid))
            return false;
        bool runBlocked = false;
        try { EnsureGuardTaskMayBeRun(foldedXml, legacyGuid); }
        catch (InvalidOperationException) { runBlocked = true; }
        if (!runBlocked) return false;
        // A different script, our path mentioned only later, an appended second
        // command, a non-scalar parameter, a 12th value, the host flag and an
        // unbalanced outer quote are all still foreign.
        string otherScript = "\"C:\\OtherVendor\\other-task.cmd\" " + legacyGuid + " 20";
        string[] rejected =
        {
            TaskFor(cmd, "/D /S /C " + otherScript),
            TaskFor(cmd, "/D /S /C \"C:\\Other\\task.cmd\" \"" + LegacyGuardScriptPath + "\""),
            TaskFor(cmd, "/D /S /C \"" + payload + " & del x\""),
            TaskFor(cmd, "/D /S /C \"" + payload.Replace("00000014", "0x14") + "\""),
            TaskFor(cmd, "/D /S /C \"" + payload + " 16\""),
            TaskFor(cmd, GuardHostFlag + " " + legacyGuid + " 20 100 10 8 15"),
            TaskFor(cmd, "/D /S /C \"" + payload),
        };
        foreach (string xml in rejected)
        {
            if (IsGuardTaskMigratable(xml) || TryReadGuardTaskGuidAnyGeneration(xml, out _))
                return false;
        }
        bool deleteRefused = false;
        try { EnsureGuardTasksMayBeDeleted(quotedXml, rejected[0]); }
        catch (InvalidOperationException) { deleteRefused = true; }
        bool replaceRefused = false;
        try { EnsureGuardTasksMayBeReplaced(quotedXml, rejected[1]); }
        catch (InvalidOperationException) { replaceRefused = true; }
        // Two generations naming two different plans must stay a conflict.
        bool conflictBlocked = false;
        string? host = GuardHostPath();
        if (host is not null)
        {
            const string otherPlan = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
            string hostXml = TaskFor(host,
                GuardHostFlag + " " + otherPlan + " 20 100 10 8 15");
            try { _ = ResolveConsistentGuardTaskGuid(plainXml, hostXml); }
            catch (InvalidOperationException) { conflictBlocked = true; }
            if (!string.Equals(ResolveConsistentGuardTaskGuid(hostXml, hostXml),
                otherPlan, StringComparison.Ordinal))
                return false;
        }
        return deleteRefused && replaceRefused && conflictBlocked;
    }

    // Fully synthetic: no COM, schtasks, powercfg, file or registry writes.
    internal static bool RunOwnedGuardTask191Smoke()
    {
        const string expectedGuid = "11111111-2222-3333-4444-555555555555";
        string? host = GuardHostPath();
        if (host is null) return false;
        string TaskFor(string command, string arguments) => new XElement("Task",
            new XElement("Actions",
                new XElement("Exec",
                    new XElement("Command", command),
                    new XElement("Arguments", arguments))))
            .ToString(SaveOptions.DisableFormatting);
        string validXml = TaskFor(host,
            GuardHostFlag + " " + expectedGuid + " 20 100 10 8 15");
        string foreignXml = TaskFor(host,
            GuardHostFlag + " C:\\OtherVendor\\other-task.cmd");
        if (!IsOwnedGuardTaskXml(validXml) || IsOwnedGuardTaskXml(foreignXml) ||
            IsOwnedGuardTaskXml(null))
            return false;
        // The same flag behind a different first argument, and a flag that only
        // starts like ours: the mode must be the whole first token.
        string shiftedXml = TaskFor(host,
            "--startup-probe " + GuardHostFlag + " " + expectedGuid + " 20 100 10 8 15");
        string prefixedXml = TaskFor(host,
            GuardHostFlag + "-extra " + expectedGuid + " 20 100 10 8 15");
        string hexXml = TaskFor(host,
            GuardHostFlag + " " + expectedGuid + " 14 0000000e 64 00000040 0a 08 0f");
        string otherBinaryXml = TaskFor(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            GuardHostFlag + " " + expectedGuid + " 20 100 10 8 15");
        if (IsOwnedGuardTaskXml(shiftedXml) || IsOwnedGuardTaskXml(prefixedXml) ||
            IsOwnedGuardTaskXml(hexXml) || IsOwnedGuardTaskXml(otherBinaryXml))
            return false;
        // The old CMD admission accepted 1..11 parameters; the host parses exactly
        // six, so a seventh is another command wearing our flag.
        if (IsOwnedGuardTaskXml(TaskFor(host,
                GuardHostFlag + " " + expectedGuid + " 20 100 10 8 15 99")) ||
            IsOwnedGuardTaskXml(TaskFor(host,
                GuardHostFlag + " " + expectedGuid + " 20 100 10 8")))
            return false;
        if (TryReadOwnedGuardTaskGuid(validXml, out string readGuid) &&
            !string.Equals(readGuid, expectedGuid, StringComparison.Ordinal))
            return false;
        EnsureGuardTasksMayBeDeleted(validXml, validXml);
        EnsureGuardTasksMayBeDeleted(null, validXml);
        EnsureGuardTasksMayBeReplaced(validXml, validXml);
        EnsureGuardTasksMayBeReplaced(null, validXml);
        bool foreignBlocked = false, foreignReplaceBlocked = false;
        try { EnsureGuardTasksMayBeDeleted(validXml, foreignXml); }
        catch (InvalidOperationException) { foreignBlocked = true; }
        try { EnsureGuardTasksMayBeReplaced(validXml, foreignXml); }
        catch (InvalidOperationException) { foreignReplaceBlocked = true; }
        if (!foreignBlocked || !foreignReplaceBlocked) return false;
        int deleted = 0, released = 0;
        object handle = new();
        try
        {
            _ = TaskSchedulerComService.DeleteRegisteredTaskIfPresent(
                () => handle, () => deleted++, _ => released++,
                _ => IsOwnedGuardTaskXml(foreignXml));
            return false;
        }
        catch (InvalidOperationException) { }
        // A quoted path in the argument position is not an Exec command: the
        // substring admission used to answer "owned" for exactly this shape.
        string echoedXml = TaskFor(host,
            GuardHostFlag + " \"" + host + "\" " + expectedGuid + " 20 100 10 8 15");
        // Compiled executable policy smoke: the old substring admission
        // accepted echo spoofing; /Run previously checked only the task name.
        EnsureGuardTaskMayBeRun(validXml, expectedGuid);
        bool runRejectedForeign = false, runRejectedWrongPlan = false;
        try { EnsureGuardTaskMayBeRun(echoedXml, expectedGuid); }
        catch (InvalidOperationException) { runRejectedForeign = true; }
        try { EnsureGuardTaskMayBeRun(validXml, "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"); }
        catch (InvalidOperationException) { runRejectedWrongPlan = true; }
        // Same-handle COM dispatch policy, fully synthetic. No live
        // Schedule.Service connection, task execution, or system mutations.
        object sameTask = new(), runningHandle = new();
        int lookups = 0, reads = 0, launches = 0, releasedTask = 0, releasedRun = 0;
        TaskSchedulerComService.RunRegisteredTaskIfAuthorized(
            () => { lookups++; return sameTask; },
            registered => {
                if (!ReferenceEquals(registered, sameTask))
                    throw new InvalidOperationException("Synthetic COM task identity changed.");
                reads++;
                return validXml;
            },
            xml => EnsureGuardTaskMayBeRun(xml, expectedGuid),
            registered => {
                if (!ReferenceEquals(registered, sameTask))
                    throw new InvalidOperationException("Synthetic COM run identity changed.");
                launches++;
                return runningHandle;
            },
            registered => {
                if (ReferenceEquals(registered, sameTask)) releasedTask++;
                if (ReferenceEquals(registered, runningHandle)) releasedRun++;
            });
        bool sameHandleForeignBlocked = false;
        try
        {
            TaskSchedulerComService.RunRegisteredTaskIfAuthorized(
                () => sameTask,
                _ => echoedXml,
                xml => EnsureGuardTaskMayBeRun(xml, expectedGuid),
                _ => { launches++; return runningHandle; },
                _ => releasedTask++);
        }
        catch (InvalidOperationException) { sameHandleForeignBlocked = true; }

        return deleted == 0 && released == 1 &&
               runRejectedForeign && runRejectedWrongPlan &&
               sameHandleForeignBlocked &&
               lookups == 1 && reads == 1 && launches == 1 &&
               releasedTask == 2 && releasedRun == 1 &&
               !IsOwnedGuardTaskXml(echoedXml) &&
               TaskXmlMatches(validXml, expectedGuid) &&
               !TaskXmlMatches(validXml, "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee") &&
               RunGuardStatus196Smoke() &&
               RunGuardStatus197Smoke() &&
               RunGuardHost198Smoke() &&
               RunGuardDefinition200Smoke() &&
               RunGuardScope201Smoke() &&
               RunGuardGuidConsistency202Smoke() &&
               RunGuardLegacyMigration203Smoke();
    }

    public static async Task DisableAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        // A task with our old name is not necessarily ours any longer.
        // Preflight BOTH definitions before deleting either task; a replaced
        // or unreadable task must leave the guard script untouched.
        string?[] preflightXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXmlBatch([TaskName, BootTaskName]), token)
            .ConfigureAwait(false);
        string? logonXml = preflightXml[0];
        string? bootXml = preflightXml[1];
        EnsureGuardTasksMayBeDeleted(logonXml, bootXml);
        // Revalidate XML from the actual COM task handle at delete time to
        // reduce the chance of deleting a concurrently replaced task.
        bool removedLogon = await Task.Run(
            () => TaskSchedulerComService.DeleteIfExists(
                TaskName, IsGuardTaskMigratable), token).ConfigureAwait(false);
        bool removedBoot = await Task.Run(
            () => TaskSchedulerComService.DeleteIfExists(
                BootTaskName, IsGuardTaskMigratable), token).ConfigureAwait(false);
        if (removedLogon || removedBoot) LogService.Info("power", "Power plan Boot/Logon guard removed.");
        // The tasks are gone, so nothing can execute the staged CMD any more.
        // Removing it is what closes the window in which a rebuilt task with the
        // same shared name could have reused it.
        RemoveLegacyGuardArtifacts();
    }

    // A partially registered guard can contain only its Boot task. Never
    // report "unconfigured" in that case: duplicate-plan cleanup uses this
    // GUID to decide whether it may delete older power plans. Likewise two
    // conflicting tasks must not silently pick the Logon task's GUID.
    internal static string? ResolveConsistentGuardTaskGuid(
        string? logonXml, string? bootXml)
    {
        string? ReadOwnedGuid(string? xml, string name)
        {
            if (xml is null) return null;
            if (!TryReadGuardTaskGuidAnyGeneration(xml, out string guid))
                throw new InvalidOperationException(
                    "Power Plan guard má cizí nebo nečitelnou definici " +
                    name + " úlohy; identifikace plánu byla zablokována.");
            return guid;
        }

        string? logonGuid = ReadOwnedGuid(logonXml, "Logon");
        string? bootGuid = ReadOwnedGuid(bootXml, "Boot");
        if (logonGuid is not null && bootGuid is not null &&
            !string.Equals(logonGuid, bootGuid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Power Plan guard Boot a Logon ukazují na rozdílné GUID; " +
                "automatické čištění napájecích plánů bylo zablokováno.");
        return logonGuid ?? bootGuid;
    }

    // Synthetic smoke: no COM, actual task, power plan or filesystem access.
    internal static bool RunGuardGuidConsistency202Smoke()
    {
        string? host = GuardHostPath();
        if (host is null) return false;
        string XmlFor(string guid) => new XElement("Task",
            new XElement("Actions", new XElement("Exec",
                new XElement("Command", host),
                new XElement("Arguments",
                    GuardHostFlag + " " + guid + " 20 100 10 8 15"))))
            .ToString(SaveOptions.DisableFormatting);
        const string first = "11111111-2222-3333-4444-555555555555";
        const string second = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        string logon = XmlFor(first);
        string boot = XmlFor(second);
        bool conflictRejected = false, foreignRejected = false;
        try { _ = ResolveConsistentGuardTaskGuid(logon, boot); }
        catch (InvalidOperationException) { conflictRejected = true; }
        try { _ = ResolveConsistentGuardTaskGuid(logon, "<Task>foreign</Task>"); }
        catch (InvalidOperationException) { foreignRejected = true; }
        return ResolveConsistentGuardTaskGuid(null, null) is null &&
               ResolveConsistentGuardTaskGuid(null, logon) == first &&
               ResolveConsistentGuardTaskGuid(logon, null) == first &&
               ResolveConsistentGuardTaskGuid(logon, logon) == first &&
               conflictRejected && foreignRejected;
    }

    public static async Task<string?> TryGetConfiguredGuidAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string?[] configuredXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXmlBatch([TaskName, BootTaskName]), token)
            .ConfigureAwait(false);
        return ResolveConsistentGuardTaskGuid(configuredXml[0], configuredXml[1]);
    }

    // The latest unfinished write must NOT be skipped in favor of an
    // earlier OK. Never read more than GuardStatusTailLimitBytes, regardless
    // of how many months the CMD task has appended to this status file.
    internal static (string? Line, bool Complete) SelectGuardStatusTail(
        ReadOnlySpan<byte> tail, bool startsMidLine)
    {
        var selected = SelectGuardStatusTailWithOffset(tail, startsMidLine);
        return (selected.Line, selected.Complete);
    }

    // RecordStart is relative to the fixed tail window. A fresh-run receipt
    // accepts only a fully completed line STARTING after the pre-run EOF.
    internal static (string? Line, bool Complete, int RecordStart)
        SelectGuardStatusTailWithOffset(ReadOnlySpan<byte> tail, bool startsMidLine)
    {
        if (tail.IsEmpty) return (null, false, -1);
        int finalNewline = tail.LastIndexOf((byte)'\n');
        if (finalNewline != tail.Length - 1)
        {
            ReadOnlySpan<byte> unfinished = tail[(finalNewline + 1)..];
            if (!IsWhitespaceStatusBytes(unfinished))
                return (DecodeStatusLine(unfinished), false, finalNewline + 1);
        }

        int cursor = finalNewline;
        while (cursor >= 0)
        {
            int previousNewline = tail[..cursor].LastIndexOf((byte)'\n');
            if (previousNewline < 0 && startsMidLine)
                return (null, false, -1); // First record is truncated.
            int recordStart = previousNewline + 1;
            ReadOnlySpan<byte> record = tail[recordStart..cursor];
            if (!IsWhitespaceStatusBytes(record))
                return (DecodeStatusLine(record), true, recordStart);
            cursor = previousNewline;
        }
        return (null, false, -1);
    }

    // Shared offset admission for async status reading and the synchronous
    // release policy smoke; no blocking on asynchronous operations.
    internal static bool IsFreshGuardStatusRecord(
        long windowStart, int recordStart, long requiredOffset) =>
        recordStart >= 0 && windowStart + recordStart >= requiredOffset;
}
