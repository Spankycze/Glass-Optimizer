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
        command = string.Empty;
        arguments = string.Empty;
        if (string.IsNullOrWhiteSpace(xml)) return false;
        try
        {
            var settings = CreateTaskXmlReaderSettings();
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var doc = XDocument.Load(reader);
            if (doc.Root is not { } root || root.Name.LocalName != "Task")
                return false;
            var actions = doc.Descendants()
                .Where(node => node.Name.LocalName == "Actions")
                .ToArray();
            if (actions.Length != 1 || actions[0].Parent != root ||
                actions[0].Name.Namespace != root.Name.Namespace)
                return false;
            var actionNodes = actions[0].Elements().ToArray();
            if (actionNodes.Length != 1 ||
                actionNodes[0].Name != root.Name.Namespace + "Exec")
                return false;
            var exec = actionNodes[0];
            var commands = exec.Elements()
                .Where(node => node.Name.LocalName == "Command").ToArray();
            var argumentsNodes = exec.Elements()
                .Where(node => node.Name.LocalName == "Arguments").ToArray();
            if (commands.Length != 1 || argumentsNodes.Length != 1 ||
                commands[0].Name.Namespace != root.Name.Namespace ||
                argumentsNodes[0].Name.Namespace != root.Name.Namespace)
                return false;
            // The core reads the values exactly as prepared here: the Command is
            // trimmed of surrounding whitespace and of the quotes around it.
            command = commands[0].Value.Trim().Trim('"');
            arguments = argumentsNodes[0].Value;
            return true;
        }
        catch (Exception ex) when (ex is XmlException or ArgumentException or
                                      InvalidOperationException or System.Security.SecurityException)
        {
            return false;
        }
    }

    internal static bool TryReadOwnedGuardTaskGuid(string? xml, out string guid)
    {
        guid = string.Empty;
        if (!TryReadGuardExecAction(xml, out string command, out string arguments))
            return false;
        string trustedHost = GuardHostPath() ?? string.Empty;
        // The core reads the same four texts the rule below slices apart.
        if (RustNativeCore.TryReadGuardExecOwnership(
                command, trustedHost, arguments, GuardHostFlag,
                out bool nativeOwned, out string? nativeGuid))
        {
            guid = nativeOwned ? nativeGuid! : string.Empty;
            return nativeOwned;
        }
        if (!string.Equals(command, trustedHost, StringComparison.OrdinalIgnoreCase) ||
            trustedHost.Length == 0)
            return false;

        var switches = GuardHostSwitches.Match(arguments);
        if (!switches.Success) return false;
        string remainder = arguments[switches.Length..].Trim();
        // No shell sits in front of the host any more, so a quote or any
        // other metacharacter here is not our command but an attempt to
        // look like one.
        if (remainder.Length == 0 || remainder.IndexOfAny(
                ['\r', '\n', '&', '|', '<', '>', '^', '%', '!', '"']) >= 0)
            return false;
        var parts = remainder.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != GuardArgumentCount ||
            !Guid.TryParseExact(parts[0], "D", out var parsed))
            return false;
        // The five scalars generated by BuildCreateArguments are decimal,
        // nonnegative and bounded by the host itself - never free-form text.
        if (parts.Skip(1).Any(part => part.Length == 0 ||
            part.Any(ch => ch < '0' || ch > '9')))
            return false;
        guid = parsed.ToString("D");
        return true;
    }

    // Ownership by the RETIRED guard generation: cmd.exe running our staged
    // script. It buys only the right to replace or delete the task, never the
    // right to run it - the script sat in a folder writable by anyone with local
    // administrator rights, so the current application must not launch it as
    // LocalSystem. Keeping it out of TryReadOwnedGuardTaskGuid is what stops a
    // stale task from reading as a healthy guard or as authorised to run.
    internal static bool TryReadLegacyGuardTaskGuid(string? xml, out string guid)
    {
        guid = string.Empty;
        if (!TryReadGuardExecAction(xml, out string command, out string arguments))
            return false;
        string trustedCmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        if (RustNativeCore.TryReadLegacyGuardExecOwnership(
                command, trustedCmd, arguments, LegacyGuardScriptPath,
                out bool nativeOwned, out string? nativeGuid))
        {
            guid = nativeOwned ? nativeGuid! : string.Empty;
            return nativeOwned;
        }
        if (!string.Equals(command, trustedCmd, StringComparison.OrdinalIgnoreCase))
            return false;

        var switches = GuardCmdSwitches.Match(arguments);
        if (!switches.Success) return false;
        string execution = arguments[switches.Length..];
        // schtasks may retain an outer CMD quote around the quoted script and its
        // parameters. Both forms must still begin with OUR script.
        bool outerQuote = execution.StartsWith("\"\"", StringComparison.Ordinal);
        if (outerQuote) execution = execution[1..];
        string script = "\"" + LegacyGuardScriptPath + "\"";
        if (!execution.StartsWith(script, StringComparison.OrdinalIgnoreCase))
            return false;
        string remainder = execution[script.Length..];
        if (remainder.Length < 2 || remainder[0] is not (' ' or '\t'))
            return false;
        remainder = remainder.Trim();
        if (outerQuote)
        {
            if (!remainder.EndsWith('"')) return false;
            remainder = remainder[..^1].TrimEnd();
        }
        if (remainder.Length == 0 || remainder.IndexOfAny(
                ['\r', '\n', '&', '|', '<', '>', '^', '%', '!', '"']) >= 0)
            return false;
        var parts = remainder.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 11 ||
            !Guid.TryParseExact(parts[0], "D", out var parsed))
            return false;
        // Additional parameters generated by BuildCreateArguments are
        // nonnegative numeric/hex scalars, never free-form shell text.
        if (parts.Skip(1).Any(part => part.Length == 0 ||
            part.Any(ch => !((ch >= '0' && ch <= '9') ||
                             (ch >= 'a' && ch <= 'f') ||
                             (ch >= 'A' && ch <= 'F')))))
            return false;
        guid = parsed.ToString("D");
        return true;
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
