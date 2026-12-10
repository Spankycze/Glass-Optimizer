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

    private static bool RunGuardLegacyMigration203Phase()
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
}

