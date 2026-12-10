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
    // Ownership of an Exec action does not establish that our automatic
    // guard will actually run as SYSTEM at ONSTART / ONLOGON. Inspect the
    // *real* root-level triggers/principal/settings rather than descriptions
    // or other metadata. Keep this distinct from ownership admission:
    // a damaged owned task must remain safe to replace/delete.
    internal static bool GuardTaskDefinitionMatches(
        string? xml, string expectedGuid, bool boot)
    {
        if (!TaskXmlMatches(xml, expectedGuid)) return false;
        return GuardTaskDefinitionMatchesPhase(xml, boot);
    }

    private static bool GuardXmlEnabled(XElement element, XNamespace ns)
    {
        XElement[] enabled = element.Elements(ns + "Enabled").ToArray();
        return enabled.Length == 0 ||
               (enabled.Length == 1 &&
                bool.TryParse(enabled[0].Value.Trim(), out bool value) && value);
    }

    // Compiled service policy smoke: inspect only constructed XML trees.
    // No Scheduler COM, processes, files or Windows mutations.
    internal static bool RunGuardDefinition200Smoke()
    {
        const string guid = "11111111-2222-3333-4444-555555555555";
        string? command = GuardHostPath();
        if (command is null) return false;
        XElement task = new("Task",
            new XElement("Triggers",
                new XElement("LogonTrigger", new XElement("Delay", "PT30S"))),
            new XElement("Principals",
                new XElement("Principal",
                    new XElement("UserId", "S-1-5-18"),
                    new XElement("RunLevel", "HighestAvailable"))),
            new XElement("Settings", new XElement("Enabled", "true")),
            new XElement("Actions",
                new XElement("Exec",
                    new XElement("Command", command),
                    new XElement("Arguments", GuardHostFlag + " " + guid +
                        " 20 100 10 8 15"))));
        string valid = task.ToString(SaveOptions.DisableFormatting);
        if (!GuardTaskDefinitionMatches(valid, guid, boot: false)) return false;
        task.Element("Triggers")!.Element("LogonTrigger")!
            .Element("Delay")!.Value = "PT15S";
        if (GuardTaskDefinitionMatches(
            task.ToString(SaveOptions.DisableFormatting), guid, boot: false))
            return false;
        task.Element("Triggers")!.Element("LogonTrigger")!
            .Element("Delay")!.Value = "PT30S";
        task.Element("Principals")!.Element("Principal")!
            .Element("UserId")!.Value = "S-1-5-19";
        return !GuardTaskDefinitionMatches(
            task.ToString(SaveOptions.DisableFormatting), guid, boot: false);
    }

    // Release smoke for all-user trigger scope and SYSTEM logon type.
    // Only synthetic task XML is inspected; no Windows tasks are touched.
    internal static bool RunGuardScope201Smoke()
    {
        const string guid = "11111111-2222-3333-4444-555555555555";
        string? host = GuardHostPath();
        if (host is null) return false;
        XElement task = new("Task",
            new XElement("Triggers",
                new XElement("LogonTrigger",
                    new XElement("Delay", "PT30S"))),
            new XElement("Principals",
                new XElement("Principal",
                    new XElement("UserId", "S-1-5-18"),
                    new XElement("LogonType", "ServiceAccount"),
                    new XElement("RunLevel", "HighestAvailable"))),
            new XElement("Actions", new XElement("Exec",
                new XElement("Command", host),
                new XElement("Arguments",
                    GuardHostFlag + " " + guid + " 20 100 10 8 15"))));
        if (!GuardTaskDefinitionMatches(
            task.ToString(SaveOptions.DisableFormatting), guid, boot: false))
            return false;
        var trigger = task.Element("Triggers")!.Element("LogonTrigger")!;
        trigger.Add(new XElement("UserId", "S-1-5-21-1-2-3-1001"));
        if (GuardTaskDefinitionMatches(
            task.ToString(SaveOptions.DisableFormatting), guid, boot: false))
            return false;
        trigger.Element("UserId")!.Remove();
        task.Element("Principals")!.Element("Principal")!
            .Element("LogonType")!.Value = "Password";
        return !GuardTaskDefinitionMatches(
            task.ToString(SaveOptions.DisableFormatting), guid, boot: false);
    }

    internal static void RunArgumentSmoke()
    {
        const string guid = "11111111-2222-3333-4444-555555555555";
        // Ownership is decided against the trusted installed host, so the smoke
        // must read back the very path the product registers; a synthetic path is
        // not trusted and would never be admitted as ours. Without an installed
        // host the product refuses to register the task at all, which is equally
        // release-blocking, so this fails rather than skipping the proof.
        string host = GuardHostPath() ?? throw new InvalidOperationException(
            "Power Plan guard argument smoke requires the installed RuntimeHost in Program Files.");
        // Distinctive values, including a performance check no branch hardcodes:
        // the CMD guard once silently reused a literal 15 ms for every profile.
        var profile = new PerformanceProfilesService.AdaptivePowerProfile(
            "Synthetic CPU", "Generic", "x64", Mobile: false, LogicalProcessors: 16,
            Epp: 23, Boost: 4, CoreMin: 31, IncThreshold: 37, DecThreshold: 41,
            IncPolicy: 2, DecPolicy: 1, PerfCheckMs: 43);

        string args = BuildCreateArguments(guid, host, boot: false, profile);
        string bootArgs = BuildCreateArguments(guid, host, boot: true, profile);
        string expectedLogon = $"\"{host}\" {GuardHostFlag} {guid} 23 31 37 41 43";
        // schtasks stores the quoted first token as <Command> and everything after
        // it as <Arguments>; only that remainder is what the host sees, so both
        // the ownership rule and the flag position are judged on it.
        string expectedArguments = expectedLogon[(host.Length + 3)..];
        string expectedQuoted = "\"" + expectedLogon.Replace("\"", "\\\"") + "\"";

        var missing = new System.Collections.Generic.List<string>();
        if (!args.Contains(TaskName, StringComparison.Ordinal)) missing.Add("task-name");
        if (!args.Contains("/SC ONLOGON", StringComparison.OrdinalIgnoreCase)) missing.Add("onlogon");
        if (!args.Contains("/DELAY 0000:30", StringComparison.OrdinalIgnoreCase)) missing.Add("logon-delay");
        if (!bootArgs.Contains(BootTaskName, StringComparison.Ordinal)) missing.Add("boot-task-name");
        if (!bootArgs.Contains("/SC ONSTART", StringComparison.OrdinalIgnoreCase)) missing.Add("onstart");
        if (!bootArgs.Contains("/DELAY 0000:15", StringComparison.OrdinalIgnoreCase)) missing.Add("boot-delay");
        if (!args.Contains("/RU SYSTEM", StringComparison.OrdinalIgnoreCase)) missing.Add("run-as-system");
        if (!args.Contains("/RL HIGHEST", StringComparison.OrdinalIgnoreCase)) missing.Add("highest");
        if (!args.Contains(expectedQuoted, StringComparison.Ordinal)) missing.Add("host-command");
        if (args.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase) ||
            args.Contains("/D /S /C", StringComparison.OrdinalIgnoreCase) ||
            args.Contains("power-plan-guard.cmd", StringComparison.OrdinalIgnoreCase))
            missing.Add("shell-layer-returned");
        // The host parses exactly six decimal values; the flag must appear once
        // and as the whole first token, or the host rejects the request instead
        // of falling through to another mode.
        if (args.CountToken(GuardHostFlag) != 1) missing.Add("payload-shape");
        // Read the registered string back through the ownership rule the way the
        // probe shows schtasks stores it: command and arguments split on the
        // quoted token. This pair is what drifted for the CMD guard.
        string registeredXml = new XElement("Task",
            new XElement("Actions", new XElement("Exec",
                new XElement("Command", host),
                new XElement("Arguments", expectedArguments))))
            .ToString(SaveOptions.DisableFormatting);
        string shellXml = new XElement("Task",
            new XElement("Actions", new XElement("Exec",
                new XElement("Command", host),
                new XElement("Arguments",
                    "/D /S /C \"" + GuardHostFlag + " " + guid + " 23 31 37 41 43\""))))
            .ToString(SaveOptions.DisableFormatting);
        if (!TaskXmlMatches(registeredXml, guid) ||
            TaskXmlMatches(registeredXml, "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee") ||
            TaskXmlMatches(shellXml, guid))
            missing.Add("registered-command-not-owned");
        if (!IsGuardHostFlagFirst(expectedArguments)) missing.Add("flag-not-first");

        if (missing.Count != 0)
            throw new InvalidOperationException(
                "Power Plan guard argument smoke failed: " + string.Join(",", missing) +
                " | args=" + args.Replace(Environment.NewLine, " "));

        LogService.Info("POWER_PLAN_GUARD_ARGUMENT_SMOKE_OK criticalNever=4 backend=runtime-host");
    }

    // The guard mode must be the whole first token of the argument string, which
    // is what makes an old host that ignores it fail closed instead of starting
    // the fan agent as LocalSystem.
    private static bool IsGuardHostFlagFirst(string taskCommand)
    {
        int flagAt = taskCommand.IndexOf(GuardHostFlag, StringComparison.Ordinal);
        if (flagAt < 0 || !taskCommand[..flagAt].All(char.IsWhiteSpace)) return false;
        int after = flagAt + GuardHostFlag.Length;
        return after == taskCommand.Length || taskCommand[after] is ' ' or '\t';
    }

    private static int CountToken(this string text, string token)
    {
        int count = 0;
        for (int at = text.IndexOf(token, StringComparison.Ordinal);
             at >= 0;
             at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}