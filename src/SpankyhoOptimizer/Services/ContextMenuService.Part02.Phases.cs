using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ContextMenuService
{

    internal static string RunIsolatedPersistenceSmokePhase(string root, string commandPath, string classicPath)
    {
        try
        {
            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", true);
            if (!CommandEnabledAt(commandPath))
                throw new InvalidOperationException("Context menu isolated command enable read-back failed.");
            using (var key = Registry.CurrentUser.OpenSubKey(commandPath))
            {
                if (!string.Equals(key?.GetValue("MUIVerb") as string, "Spanky smoke", StringComparison.Ordinal) ||
                    key?.GetValue("HasLUAShield") != null)
                    throw new InvalidOperationException("Context menu isolated command values are incorrect.");
            }
            using (var cmd = Registry.CurrentUser.OpenSubKey(commandPath + @"\command"))
            {
                if (!string.Equals(cmd?.GetValue(null) as string, "cmd.exe /c exit 0", StringComparison.Ordinal))
                    throw new InvalidOperationException("Context menu isolated command payload is incorrect.");
            }

            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", false);
            if (CommandEnabledAt(commandPath))
                throw new InvalidOperationException("Context menu isolated command disable read-back failed.");

            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", true, elevated: true);
            using (var key = Registry.CurrentUser.OpenSubKey(commandPath))
            {
                if (key?.GetValue("HasLUAShield") == null)
                    throw new InvalidOperationException("Context menu isolated elevated command marker is missing.");
            }
            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", false);

            SetClassicMenuAt(classicPath, true);
            if (!ClassicMenuEnabledAt(classicPath))
                throw new InvalidOperationException("Context menu isolated classic enable read-back failed.");
            SetClassicMenuAt(classicPath, false);
            if (ClassicMenuEnabledAt(classicPath))
                throw new InvalidOperationException("Context menu isolated classic disable read-back failed.");

            using (var leftoverCommand = Registry.CurrentUser.OpenSubKey(commandPath))
            using (var leftoverClassic = Registry.CurrentUser.OpenSubKey(classicPath))
            {
                if (leftoverCommand != null || leftoverClassic != null)
                    throw new InvalidOperationException("Context menu isolated smoke left real keys behind.");
            }

            return "CONTEXT_MENU_PERSISTENCE_ISOLATED_SMOKE_OK writeReadback=true cleanup=true actualUserSettingsTouched=false";
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { }
        }
    }
}
