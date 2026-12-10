using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Grid? _communityCursorDialog;
    private Action? _closeCommunityCursorDialog;

    private async Task ShowCommunityCursorPopupAsync()
    {
        if (_communityCursorDialog != null)
        {
            // Keep one owner while its backend mutation is still running.
            return;
        }

        var state = CreateCursorPopupState();
        (var overlay, var card, var root, var search, var countText, var categoryRow, var categoryScroll, var cardsHost, var cardsScroll, var status, var actionBar) = BuildCommunityCursorShell(state.RebuildState.SelectedPack);
        state.Overlay = overlay; state.Card = card; state.Root = root; state.Search = search;
        state.CountText = countText; state.CategoryRow = categoryRow; state.CategoryScroll = categoryScroll;
        state.CardsHost = cardsHost; state.CardsScroll = cardsScroll; state.Status = status; state.ActionBar = actionBar;
        state.Completion = new TaskCompletionSource<bool>();
        state.Closed = false;
        state.Applying = false;
        state.ApplyCts = null;
        // Apply is synchronous registry work; cancel/timeout only stops waiting, so block overlap until it ends.
        state.PendingApplyTask = null;
        state.PopupCloseButton = null;
        state.ResizeHandler = (_, _) =>
        {
            // Resize can fire several times for the same effective modal
            // geometry. Avoid redundant dependency-property writes that force
            // another WinUI measure/arrange pass while the user drags a window.
            double maxHeight = DialogMaxHeight(760);
            if (Math.Abs(state.Card.MaxHeight - maxHeight) > .1)
                state.Card.MaxHeight = maxHeight;
            double contentHeight = Math.Max(240, maxHeight - 50);
            if (double.IsNaN(state.Root.Height) || Math.Abs(state.Root.Height - contentHeight) > .1)
                state.Root.Height = contentHeight;
            if (state.Overlay.Children.FirstOrDefault() is Grid host)
            {
                double hostWidth = Math.Min(560, Math.Max(320, RootGrid.ActualWidth - 48));
                if (double.IsNaN(host.Width) || Math.Abs(host.Width - hostWidth) > .1)
                    host.Width = hostWidth;
                if (double.IsNaN(host.MaxWidth) || Math.Abs(host.MaxWidth - hostWidth) > .1)
                    host.MaxWidth = hostWidth;
                if (Math.Abs(host.MaxHeight - maxHeight) > .1)
                    host.MaxHeight = maxHeight;
            }
        };
        state.WindowCloseRegistration = default;
        _communityCursorDialog = overlay;
        _closeCommunityCursorDialog = () => CursorCloseDialog(state);
        state.WindowCloseRegistration = _windowLifetimeCts.Token.Register(() =>
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => CursorCloseDialog(state, force: true));
        });
        BuildCursorPopupButtons(state);

        RebuildCommunityCursorCards(state.RebuildState, state.Packs, state.CategoryRow, state.CardsHost, state.CountText, state.Status, state.ApplyActionButton, state.Closed, state.Applying, state.CategoryChips, state.Search);

        try
        {
            state.PopupCloseButton = MountDialog(overlay, card, () => CursorCloseDialog(state));
            RootGrid.SizeChanged += state.ResizeHandler;
            await state.Completion.Task;
        }
        finally
        {
            CursorCloseDialog(state);
            if (ReferenceEquals(_communityCursorDialog, overlay))
            {
                _communityCursorDialog = null;
                _closeCommunityCursorDialog = null;
            }
        }

        if (state.Applied)
            BuildCursorPageRefresh();
    }
}


