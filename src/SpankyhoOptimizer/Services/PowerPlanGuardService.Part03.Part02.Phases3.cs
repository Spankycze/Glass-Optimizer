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

    internal static bool RunGuardScope201SmokePhase(string guid, XElement task)
    {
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
}
