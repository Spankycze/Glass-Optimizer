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
        return RunGuardLegacyMigration203Phase();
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
