using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private (System.Diagnostics.Stopwatch Perf, int CacheStart, ContextMenuUiState State, long IntroMs) BuildContextMenuIntro()
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        int cacheStart = ContentStack.Children.Count;
        var contextState = new ContextMenuUiState();
        var intro = new StackPanel { Spacing = 5 };
        intro.Children.Add(new TextBlock { Text = "Pravé tlačítko ve Windows 11", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush() });
        intro.Children.Add(new TextBlock { Text = "Doporučený režim: plné menu hned napoprvé, transparency ON a Power / systémové nástroje v hover submenu bez duplicit.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        ContentStack.Children.Add(BuildSectionHero("ui", "Explorer", "Kontextové menu", "Klasické menu, vlastní příkazy a správa rozšíření", null));
        ContentStack.Children.Add(BuildSectionSurface("ui", "Kontextové menu", "Bez mazání systémových souborů", intro));
        long introMs = perf.ElapsedMilliseconds;
        return (perf, cacheStart, contextState, introMs);
    }

    private long BuildContextMenuToggles(ContextMenuUiState contextState, System.Diagnostics.Stopwatch perf, long introMs)
    {
        var classic = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        classic.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, classic, ContextMenuService.SetClassicMenu,
                ContextMenuService.ClassicMenuEnabled, restartExplorer: true),
            "ui", "Context menu classic toggle");
        var terminal = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        terminal.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, terminal, ContextMenuService.SetTerminalHere,
                ContextMenuService.TerminalHereEnabled, restartExplorer: true),
            "ui", "Context menu terminal toggle");

        var cmd = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        cmd.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, cmd, ContextMenuService.SetCmdHere,
                ContextMenuService.CmdHereEnabled, restartExplorer: true),
            "ui", "Context menu CMD toggle");

        var powershell = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        powershell.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, powershell, ContextMenuService.SetPowerShellHere,
                ContextMenuService.PowerShellHereEnabled, restartExplorer: true),
            "ui", "Context menu PowerShell toggle");

        var adminPowerShell = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        adminPowerShell.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, adminPowerShell, ContextMenuService.SetAdminPowerShellHere,
                ContextMenuService.AdminPowerShellHereEnabled, restartExplorer: true),
            "ui", "Context menu admin PowerShell toggle");

        var adminTerminal = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        adminTerminal.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, adminTerminal, ContextMenuService.SetAdminTerminalHere,
                ContextMenuService.AdminTerminalHereEnabled, restartExplorer: true),
            "ui", "Context menu admin terminal toggle");

        var notepad = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        notepad.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, notepad, ContextMenuService.SetNotepad,
                ContextMenuService.NotepadEnabled, restartExplorer: true),
            "ui", "Context menu Notepad toggle");

        var copyPath = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        copyPath.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, copyPath, ContextMenuService.SetCopyPath,
                ContextMenuService.CopyPathEnabled, restartExplorer: true),
            "ui", "Context menu copy path toggle");

        var take = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        take.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyTakeOwnershipToggleAsync(contextState, take),
            "ui", "Context menu take ownership toggle");

        var sha256 = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        sha256.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, sha256, ContextMenuService.SetSha256, ContextMenuService.Sha256Enabled, restartExplorer: true),
            "ui", "Context menu SHA256 toggle");
        var newFile = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        newFile.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, newFile, ContextMenuService.SetNewEmptyFile, ContextMenuService.NewEmptyFileEnabled, restartExplorer: true),
            "ui", "Context menu new file toggle");
        var vsCode = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        vsCode.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, vsCode, ContextMenuService.SetVsCode, ContextMenuService.VsCodeEnabled, restartExplorer: true),
            "ui", "Context menu VS Code toggle");
        var advancedStartup = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        advancedStartup.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, advancedStartup, ContextMenuService.SetAdvancedStartup, ContextMenuService.AdvancedStartupEnabled, restartExplorer: true),
            "ui", "Context menu advanced startup toggle");
        var restartExplorer = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        restartExplorer.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, restartExplorer, ContextMenuService.SetRestartExplorer, ContextMenuService.RestartExplorerEnabled, restartExplorer: true),
            "ui", "Context menu restart Explorer toggle");
        var taskManager = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        taskManager.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, taskManager, ContextMenuService.SetTaskManager, ContextMenuService.TaskManagerEnabled, restartExplorer: true),
            "ui", "Context menu Task Manager toggle");
        var deviceManager = new ToggleSwitch { IsOn = false, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        deviceManager.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyContextToggleAsync(contextState, deviceManager, ContextMenuService.SetDeviceManager, ContextMenuService.DeviceManagerEnabled, restartExplorer: true),
            "ui", "Context menu Device Manager toggle");
        contextState.Classic = classic;
        contextState.Terminal = terminal;
        contextState.Cmd = cmd;
        contextState.PowerShell = powershell;
        contextState.AdminPowerShell = adminPowerShell;
        contextState.AdminTerminal = adminTerminal;
        contextState.Notepad = notepad;
        contextState.CopyPath = copyPath;
        contextState.Take = take;
        contextState.Sha256 = sha256;
        contextState.NewFile = newFile;
        contextState.VsCode = vsCode;
        contextState.AdvancedStartup = advancedStartup;
        contextState.RestartExplorer = restartExplorer;
        contextState.TaskManager = taskManager;
        contextState.DeviceManager = deviceManager;
        long toggleMs = perf.ElapsedMilliseconds - introMs;
        return toggleMs;
    }
}

