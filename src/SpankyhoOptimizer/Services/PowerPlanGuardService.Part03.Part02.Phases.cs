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

    internal static bool GuardTaskDefinitionMatchesPhase(string? xml, bool boot)
    {
        try
        {
            var settings = CreateTaskXmlReaderSettings();
            using var reader = XmlReader.Create(new StringReader(xml!), settings);
            var doc = XDocument.Load(reader);
            if (doc.Root is not { } root || root.Name.LocalName != "Task")
                return false;
            XNamespace ns = root.Name.Namespace;

            // Exactly one root-level Triggers containing only our trigger.
            var triggersNodes = doc.Descendants(ns + "Triggers").ToArray();
            if (triggersNodes.Length != 1 || triggersNodes[0].Parent != root)
                return false;
            XElement[] triggers = triggersNodes[0].Elements().ToArray();
            if (triggers.Length != 1 ||
                triggers[0].Name != ns + (boot ? "BootTrigger" : "LogonTrigger"))
                return false;
            XElement trigger = triggers[0];
            if (!GuardXmlEnabled(trigger, ns)) return false;
            // /SC ONLOGON without a user filter must cover EVERY logon.
            // An EndBoundary would silently stop our automatic protection.
            // Repetition would schedule unintended extra SYSTEM runs.
            if (trigger.Elements(ns + "UserId").Any() ||
                trigger.Elements(ns + "EndBoundary").Any() ||
                trigger.Elements(ns + "Repetition").Any())
                return false;
            var delay = trigger.Elements(ns + "Delay").ToArray();
            if (delay.Length != 1 ||
                XmlConvert.ToTimeSpan(delay[0].Value) !=
                TimeSpan.FromSeconds(boot ? 15 : 30))
                return false;

            // Scheduler's built-in LocalSystem SID, with its common
            // account-name serializations. Reject GroupId or another user.
            var principalNodes = doc.Descendants(ns + "Principals").ToArray();
            if (principalNodes.Length != 1 ||
                principalNodes[0].Parent != root)
                return false;
            XElement[] principals = principalNodes[0].Elements().ToArray();
            if (principals.Length != 1 || principals[0].Name != ns + "Principal")
                return false;
            var users = principals[0].Elements(ns + "UserId").ToArray();
            var levels = principals[0].Elements(ns + "RunLevel").ToArray();
            var logonTypes = principals[0].Elements(ns + "LogonType").ToArray();
            if (users.Length != 1 || levels.Length != 1 ||
                logonTypes.Length > 1 ||
                (logonTypes.Length == 1 &&
                 !string.Equals(logonTypes[0].Value.Trim(), "ServiceAccount",
                     StringComparison.OrdinalIgnoreCase)) ||
                principals[0].Elements(ns + "GroupId").Any())
                return false;
            string user = users[0].Value.Trim();
            if (!string.Equals(user, "S-1-5-18", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(user, "SYSTEM", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(user, @"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(levels[0].Value.Trim(), "HighestAvailable",
                    StringComparison.OrdinalIgnoreCase))
                return false;

            // An explicitly disabled task will not run at its trigger.
            var settingsNodes = doc.Descendants(ns + "Settings").ToArray();
            return settingsNodes.Length <= 1 &&
                   (settingsNodes.Length == 0 ||
                    (settingsNodes[0].Parent == root &&
                     GuardXmlEnabled(settingsNodes[0], ns)));
        }
        catch (Exception ex) when (ex is XmlException or ArgumentException or
                                      FormatException or OverflowException or
                                      InvalidOperationException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
