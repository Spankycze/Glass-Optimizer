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
    // Running the scheduled task is privileged: the host binary must still be
    // the trusted, current one when IRegisteredTask.Run is called, not only when
    // the task was registered. EnsureGuardHostMayBeRun is synchronous and small
    // enough for the already backgrounded COM callback.
    public static async Task<long> RunNowAsync(
        string expectedGuid, CancellationToken token = default)
    {
        if (!Guid.TryParse(expectedGuid, out var parsed))
            throw new ArgumentException("Power plan GUID není platný.", nameof(expectedGuid));
        token.ThrowIfCancellationRequested();
        string normalized = parsed.ToString("D");
        long statusCursor = CaptureGuardStatusCursor();
        await Task.Run(() => TaskSchedulerComService.RunAuthorizedTask(
            TaskName,
            xml =>
            {
                EnsureGuardTaskMayBeRun(xml, normalized);
                EnsureGuardHostMayBeRun();
            },
            token), token).ConfigureAwait(false);
        return statusCursor;
    }

    // A registered task name is not proof that the task still belongs to
    // this optimizer. Only a single actual Exec action invoking OUR installed
    // RuntimeHost with the guard flag may be deleted as Power Plan guard.
    // Do not accept strings found in XML description/metadata/other actions.
    // This is the CURRENT generation: it answers "is my plan protected by our
    // guard, and may the task be run", so a retired script task is deliberately
    // not enough. Takeover of a task is IsGuardTaskMigratable instead.
    internal static bool IsOwnedGuardTaskXml(string? xml) =>
        TryReadOwnedGuardTaskGuid(xml, out _);

    // A path merely mentioned in an argument is not proof of ownership: the
    // Exec command must BE the trusted installed host and its arguments must
    // start with the guard flag, followed by exactly the six values the host
    // parses. Never accept a second command, redirection, expansion or
    // arbitrary argument text.
    // Return the GUID from this verified action only (never Description/XML).

    // Task XML is parsed only with DTD and external resolvers disabled and a
    // bounded document size; both guard readers share that exact policy.
    private static XmlReaderSettings CreateTaskXmlReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 256 * 1024
    };

    // Both guard readers share one structural fact and one refusal policy: a Task
    // with a single Actions node holding a single Exec with exactly one Command and
    // one Arguments. Which of those texts makes the action ours is a decision, so
    // it lives in the native core; the shape is not a decision, so it stays here.
    private static bool TryReadGuardExecAction(
        string? xml, out string command, out string arguments)
    {
        return TryReadGuardExecActionPhase(xml, out command, out arguments);
    }

    internal static bool TryReadOwnedGuardTaskGuid(string? xml, out string guid)
    {
        return TryReadOwnedGuardTaskGuidPhase(xml, out guid);
    }

    // Ownership by the RETIRED guard generation: cmd.exe running our staged
    // script. It buys only the right to replace or delete the task, never the
    // right to run it - the script sat in a folder writable by anyone with local
    // administrator rights, so the current application must not launch it as
    // LocalSystem. Keeping it out of TryReadOwnedGuardTaskGuid is what stops a
    // stale task from reading as a healthy guard or as authorised to run.
    internal static bool TryReadLegacyGuardTaskGuid(string? xml, out string guid)
    {
        return TryReadLegacyGuardTaskGuidPhase(xml, out guid);
    }

    // May this task be taken over? Either generation counts: the current host
    // action, or the retired script action this release exists to migrate.
    internal static bool IsGuardTaskMigratable(string? xml) =>
        TryReadOwnedGuardTaskGuid(xml, out _) || TryReadLegacyGuardTaskGuid(xml, out _);

    // Which plan does a guard task of OURS point at, in either generation? A
    // retired task still protects that plan, and automatic power plan cleanup must
    // not delete a scheme the machine is still scheduled to repair, so the older
    // shape has to answer here too. The current generation wins if both read.
    internal static bool TryReadGuardTaskGuidAnyGeneration(string? xml, out string guid)
    {
        if (TryReadOwnedGuardTaskGuid(xml, out guid)) return true;
        return TryReadLegacyGuardTaskGuid(xml, out guid);
    }

    // The /Create /F flag is destructive too. Only absent tasks or tasks
    // whose actual XML matches our guard - in either generation - may be
    // replaced, because a machine upgraded from the script guard has to be able
    // to migrate. COM read errors propagate instead of being treated as absence.
    internal static void EnsureGuardTasksMayBeReplaced(
        string? logonXml, string? bootXml)
    {
        if ((logonXml is not null && !IsGuardTaskMigratable(logonXml)) ||
            (bootXml is not null && !IsGuardTaskMigratable(bootXml)))
            throw new InvalidOperationException(
                "Power Plan guard má cizí nebo neočekávanou definici úlohy; přepsání bylo zablokováno.");
    }

    // Validate both before touching either one. Missing tasks are fine,
    // but a replaced, unreadable or structurally foreign task blocks ALL
    // removals and keeps the associated guard script for safe inspection.
    internal static void EnsureGuardTasksMayBeDeleted(
        string? logonXml, string? bootXml)
    {
        if ((logonXml is not null && !IsGuardTaskMigratable(logonXml)) ||
            (bootXml is not null && !IsGuardTaskMigratable(bootXml)))
            throw new InvalidOperationException(
                "Power Plan guard má cizí nebo neočekávanou definici úlohy; odstranění bylo zablokováno.");
    }


}
