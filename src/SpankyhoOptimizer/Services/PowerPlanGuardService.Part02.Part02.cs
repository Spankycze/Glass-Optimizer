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


}
