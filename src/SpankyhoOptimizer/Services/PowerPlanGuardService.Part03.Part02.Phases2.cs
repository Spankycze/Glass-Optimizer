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

    internal static void RunArgumentSmokePhase(string guid, string host, string args, string bootArgs, string expectedArguments, string expectedQuoted, System.Collections.Generic.List<string> missing)
    {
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
}
