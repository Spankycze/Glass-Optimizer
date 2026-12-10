using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ContextMenuService
{

    public static IReadOnlyDictionary<string, bool> ReadOurEntryStatesPhase()
    {
        return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["Klasické menu"] = ClassicMenuEnabled(),
            ["Terminal"] = TerminalHereEnabled(),
            ["CMD"] = CmdHereEnabled(),
            ["PowerShell"] = PowerShellHereEnabled(),
            ["Admin PowerShell"] = AdminPowerShellHereEnabled(),
            ["Admin Terminal"] = AdminTerminalHereEnabled(),
            ["Notepad"] = NotepadEnabled(),
            ["Copy path"] = CopyPathEnabled(),
            ["Take Ownership"] = TakeOwnershipEnabled(),
            ["SHA256"] = Sha256Enabled(),
            ["New empty file"] = NewEmptyFileEnabled(),
            ["VS Code"] = VsCodeEnabled(),
            ["Advanced startup"] = AdvancedStartupEnabled(),
            ["Restart Explorer"] = RestartExplorerEnabled(),
            ["Task Manager"] = TaskManagerEnabled(),
            ["Device Manager"] = DeviceManagerEnabled()
        };
    }
}
