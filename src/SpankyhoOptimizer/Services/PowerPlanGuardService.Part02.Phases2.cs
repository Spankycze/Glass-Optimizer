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

    private static bool TryReadGuardExecActionPhase(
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
}

