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
    private sealed class ContextMenuUiState
    {
        public List<UIElement> Elements { get; } = new();
        public ToggleSwitch Classic { get; set; } = null!;
        public ToggleSwitch Terminal { get; set; } = null!;
        public ToggleSwitch Cmd { get; set; } = null!;
        public ToggleSwitch PowerShell { get; set; } = null!;
        public ToggleSwitch AdminPowerShell { get; set; } = null!;
        public ToggleSwitch AdminTerminal { get; set; } = null!;
        public ToggleSwitch Notepad { get; set; } = null!;
        public ToggleSwitch CopyPath { get; set; } = null!;
        public ToggleSwitch Take { get; set; } = null!;
        public ToggleSwitch Sha256 { get; set; } = null!;
        public ToggleSwitch NewFile { get; set; } = null!;
        public ToggleSwitch VsCode { get; set; } = null!;
        public ToggleSwitch AdvancedStartup { get; set; } = null!;
        public ToggleSwitch RestartExplorer { get; set; } = null!;
        public ToggleSwitch TaskManager { get; set; } = null!;
        public ToggleSwitch DeviceManager { get; set; } = null!;
        public bool Busy { get; set; }
    }

    private ContextMenuUiState? _contextMenuUiCache;
    private DateTime _contextMenuUiCacheAt;
    private readonly SemaphoreSlim _contextMenuToggleGate = new(1, 1);
    private static readonly TimeSpan ContextMenuStateFreshness = TimeSpan.FromSeconds(5);

    private sealed record ContextMenuStateSnapshot(
        bool Classic,
        bool Terminal,
        bool Cmd,
        bool PowerShell,
        bool AdminPowerShell,
        bool AdminTerminal,
        bool Notepad,
        bool CopyPath,
        bool Take,
        bool Sha256,
        bool NewFile,
        bool VsCode,
        bool AdvancedStartup,
        bool RestartExplorer,
        bool TaskManager,
        bool DeviceManager);

    private static IEnumerable<ToggleSwitch> ContextMenuToggles(ContextMenuUiState state)
    {
        yield return state.Classic;
        yield return state.Terminal;
        yield return state.Cmd;
        yield return state.PowerShell;
        yield return state.AdminPowerShell;
        yield return state.AdminTerminal;
        yield return state.Notepad;
        yield return state.CopyPath;
        yield return state.Take;
        yield return state.Sha256;
        yield return state.NewFile;
        yield return state.VsCode;
        yield return state.AdvancedStartup;
        yield return state.RestartExplorer;
        yield return state.TaskManager;
        yield return state.DeviceManager;
    }

    private static void SetContextMenuTogglesEnabled(ContextMenuUiState state, bool enabled)
    {
        foreach (ToggleSwitch item in ContextMenuToggles(state))
            item.IsEnabled = enabled;
    }

    private static ContextMenuStateSnapshot ReadContextMenuStateSnapshot() => new(
        ContextMenuService.ClassicMenuEnabled(),
        ContextMenuService.TerminalHereEnabled(),
        ContextMenuService.CmdHereEnabled(),
        ContextMenuService.PowerShellHereEnabled(),
        ContextMenuService.AdminPowerShellHereEnabled(),
        ContextMenuService.AdminTerminalHereEnabled(),
        ContextMenuService.NotepadEnabled(),
        ContextMenuService.CopyPathEnabled(),
        ContextMenuService.TakeOwnershipEnabled(),
        ContextMenuService.Sha256Enabled(),
        ContextMenuService.NewEmptyFileEnabled(),
        ContextMenuService.VsCodeEnabled(),
        ContextMenuService.AdvancedStartupEnabled(),
        ContextMenuService.RestartExplorerEnabled(),
        ContextMenuService.TaskManagerEnabled(),
        ContextMenuService.DeviceManagerEnabled());

    private void ApplyContextMenuStateSnapshot(ContextMenuUiState state, ContextMenuStateSnapshot snapshot)
    {
        state.Busy = true;
        try
        {
            state.Classic.IsOn = snapshot.Classic;
            state.Terminal.IsOn = snapshot.Terminal;
            state.Cmd.IsOn = snapshot.Cmd;
            state.PowerShell.IsOn = snapshot.PowerShell;
            state.AdminPowerShell.IsOn = snapshot.AdminPowerShell;
            state.AdminTerminal.IsOn = snapshot.AdminTerminal;
            state.Notepad.IsOn = snapshot.Notepad;
            state.CopyPath.IsOn = snapshot.CopyPath;
            state.Take.IsOn = snapshot.Take;
            state.Sha256.IsOn = snapshot.Sha256;
            state.NewFile.IsOn = snapshot.NewFile;
            state.VsCode.IsOn = snapshot.VsCode;
            state.AdvancedStartup.IsOn = snapshot.AdvancedStartup;
            state.RestartExplorer.IsOn = snapshot.RestartExplorer;
            state.TaskManager.IsOn = snapshot.TaskManager;
            state.DeviceManager.IsOn = snapshot.DeviceManager;
            _contextMenuUiCacheAt = DateTime.UtcNow;
        }
        finally
        {
            state.Busy = false;
        }
    }

    private int _contextMenuRefreshVersion;

    private async Task RefreshContextMenuUiStateAsync(ContextMenuUiState state, bool force = false)
    {
        int generation = _navigationGeneration;
        int refreshVersion = System.Threading.Interlocked.Increment(ref _contextMenuRefreshVersion);
        if (!force && DateTime.UtcNow - _contextMenuUiCacheAt <= ContextMenuStateFreshness)
        {
            if (refreshVersion == System.Threading.Volatile.Read(ref _contextMenuRefreshVersion))
                state.Busy = false;
            return;
        }

        try
        {
            ContextMenuStateSnapshot snapshot = await Task.Run(ReadContextMenuStateSnapshot).ConfigureAwait(false);
            bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (refreshVersion != System.Threading.Volatile.Read(ref _contextMenuRefreshVersion)) return;
                if (generation == _navigationGeneration && _section == "ui" && ReferenceEquals(_contextMenuUiCache, state))
                    ApplyContextMenuStateSnapshot(state, snapshot);
                else
                    state.Busy = false;
            });
            if (!queued && refreshVersion == System.Threading.Volatile.Read(ref _contextMenuRefreshVersion))
                state.Busy = false;
        }
        catch (Exception ex)
        {
            if (refreshVersion == System.Threading.Volatile.Read(ref _contextMenuRefreshVersion))
                state.Busy = false;
            LogService.Error("ui", "Context Menu state refresh failed", ex);
        }
    }

    private void ScheduleContextMenuUiStateRefresh(ContextMenuUiState state, bool force = false)
    {
        state.Busy = true;
        SafeTaskService.Forget(
            RefreshContextMenuUiStateAsync(state, force),
            "ui",
            "Context Menu state refresh");
    }

    private bool RefreshContextMenuUiStateIfStale(ContextMenuUiState state, bool force = false)
    {
        DateTime now = DateTime.UtcNow;
        if (!force && now - _contextMenuUiCacheAt <= ContextMenuStateFreshness)
            return false;

        state.Busy = true;
        try
        {
            state.Classic.IsOn = ContextMenuService.ClassicMenuEnabled();
            state.Terminal.IsOn = ContextMenuService.TerminalHereEnabled();
            state.Cmd.IsOn = ContextMenuService.CmdHereEnabled();
            state.PowerShell.IsOn = ContextMenuService.PowerShellHereEnabled();
            state.AdminPowerShell.IsOn = ContextMenuService.AdminPowerShellHereEnabled();
            state.AdminTerminal.IsOn = ContextMenuService.AdminTerminalHereEnabled();
            state.Notepad.IsOn = ContextMenuService.NotepadEnabled();
            state.CopyPath.IsOn = ContextMenuService.CopyPathEnabled();
            state.Take.IsOn = ContextMenuService.TakeOwnershipEnabled();
            state.Sha256.IsOn = ContextMenuService.Sha256Enabled();
            state.NewFile.IsOn = ContextMenuService.NewEmptyFileEnabled();
            state.VsCode.IsOn = ContextMenuService.VsCodeEnabled();
            state.AdvancedStartup.IsOn = ContextMenuService.AdvancedStartupEnabled();
            state.RestartExplorer.IsOn = ContextMenuService.RestartExplorerEnabled();
            state.TaskManager.IsOn = ContextMenuService.TaskManagerEnabled();
            state.DeviceManager.IsOn = ContextMenuService.DeviceManagerEnabled();
            _contextMenuUiCacheAt = now;
            return true;
        }
        finally { state.Busy = false; }
    }

}
