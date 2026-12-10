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

    internal async Task RunContextMenuUiSmokeAsyncPhase()
    {
        await NavigateSubSectionFromUiAsync("ui", "Context Menu");
        var state = _contextMenuUiCache
            ?? throw new InvalidOperationException("Context Menu UI cache nebyla vytvořena.");

        ToggleSwitch[] toggles =
        {
            state.Classic, state.Terminal, state.Cmd, state.PowerShell,
            state.AdminPowerShell, state.AdminTerminal, state.Notepad, state.CopyPath, state.Take
        };
        if (toggles.Length != 9 || toggles.Any(x => x == null))
            throw new InvalidOperationException("Context Menu toggle coverage mismatch.");

        foreach (var toggle in toggles)
        {
            if (toggle.Header != null ||
                !string.IsNullOrWhiteSpace(toggle.OnContent?.ToString()) ||
                !string.IsNullOrWhiteSpace(toggle.OffContent?.ToString()))
                throw new InvalidOperationException("Context Menu toggle znovu používá Header/OnContent/OffContent text.");
        }

        var backendChecks = new (string Name, Func<bool> Get)[]
        {
            ("Classic", ContextMenuService.ClassicMenuEnabled),
            ("Terminal", ContextMenuService.TerminalHereEnabled),
            ("CMD", ContextMenuService.CmdHereEnabled),
            ("PowerShell", ContextMenuService.PowerShellHereEnabled),
            ("Admin PowerShell", ContextMenuService.AdminPowerShellHereEnabled),
            ("Admin Terminal", ContextMenuService.AdminTerminalHereEnabled),
            ("Notepad", ContextMenuService.NotepadEnabled),
            ("Copy Path", ContextMenuService.CopyPathEnabled),
            ("Take Ownership", ContextMenuService.TakeOwnershipEnabled)
        };
        // Read-only stability checks on the real menu; the real enable/disable
        // and read-back logic is exercised in a disposable app-owned test key.
        foreach (var check in backendChecks)
        {
            bool first = check.Get();
            bool second = check.Get();
            if (first != second)
                throw new InvalidOperationException($"Context Menu backend read není stabilní: {check.Name}.");
        }
        LogService.Info("ui", ContextMenuService.RunIsolatedPersistenceSmoke());

        // Top-level cards are intentionally compacted: hero + intro + quick toggles + maintenance.
        // Validate functional coverage above instead of depending on the old number of wrapper cards.
        if (state.Elements.Count < 4)
            throw new InvalidOperationException($"Context Menu UI je neúplné: elements={state.Elements.Count}.");

        LogService.Info("ui", $"CONTEXT_MENU_UI_SMOKE_OK toggles={toggles.Length} elements={state.Elements.Count} actualUserSettingsTouched=false");
    }
}

