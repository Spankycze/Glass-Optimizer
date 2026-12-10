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

    private async Task ApplyTakeOwnershipToggleAsyncPhase(ContextMenuUiState state, ToggleSwitch take)
    {
        try
        {
            if (take.IsOn && !await ShowStyledConfirmAsync(
                "Převzít vlastnictví",
                "Přidá do kontextového menu pokročilou změnu vlastníka a oprávnění. Používej ji jen tam, kde je to opravdu potřeba.",
                "Přidat", "Zrušit", "Pokročilé kontextové menu"))
            {
                take.IsOn = ContextMenuService.TakeOwnershipEnabled();
                return;
            }

            bool requested = take.IsOn;
            ContextMenuService.SetTakeOwnership(requested);
            bool actual = ContextMenuService.TakeOwnershipEnabled();
            if (actual != requested)
                throw new InvalidOperationException($"Ověření změny vlastnictví nesouhlasí. Požadováno: {requested}, skutečnost: {actual}.");
            if (take.IsOn != actual) take.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;
            LogService.Info("ui", $"CONTEXT_MENU_TAKE_OWNERSHIP requested={requested} actual={actual}");
            await WindowsActions.RestartExplorerAsync();
            bool postRestart = ContextMenuService.TakeOwnershipEnabled();
            if (postRestart != requested)
                throw new InvalidOperationException($"Stav převzetí vlastnictví se po restartu Exploreru změnil. Požadováno: {requested}, skutečnost: {postRestart}.");
            if (take.IsOn != postRestart) take.IsOn = postRestart;
            _contextMenuUiCacheAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            bool actual = ContextMenuService.TakeOwnershipEnabled();
            if (take.IsOn != actual) take.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;
            await ShowMessageAsync("Context Menu", ex.Message);
        }
        finally
        {
            SetContextMenuTogglesEnabled(state, true);
            state.Busy = false;
            _contextMenuToggleGate.Release();
        }
    }
}
