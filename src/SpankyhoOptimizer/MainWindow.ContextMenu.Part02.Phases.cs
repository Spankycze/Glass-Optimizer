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

    private async Task ApplyContextToggleAsyncPhase(ContextMenuUiState state, ToggleSwitch toggle, Action<bool> setter, Func<bool> getter, bool restartExplorer, bool requested)
    {
        try
        {
            setter(requested);
            bool actual = getter();
            LogService.Info("ui", $"CONTEXT_MENU_TOGGLE requested={requested} actual={actual}");

            if (actual != requested)
                throw new InvalidOperationException($"Context Menu read-back nesouhlasí. Požadováno: {requested}, skutečnost: {actual}.");

            if (toggle.IsOn != actual) toggle.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;

            if (restartExplorer)
            {
                await WindowsActions.RestartExplorerAsync();
                bool postRestart = getter();
                if (postRestart != requested)
                    throw new InvalidOperationException($"Context Menu stav se po restartu Exploreru změnil. Požadováno: {requested}, skutečnost: {postRestart}.");
                if (toggle.IsOn != postRestart) toggle.IsOn = postRestart;
                _contextMenuUiCacheAt = DateTime.UtcNow;
                LogService.Info("ui", $"CONTEXT_MENU_POST_RESTART requested={requested} actual={postRestart}");
            }
        }
        catch (Exception ex)
        {
            bool actual = getter();
            if (toggle.IsOn != actual) toggle.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;
            LogService.Error("ui", $"Context Menu toggle failed requested={requested} actual={actual}", ex);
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
