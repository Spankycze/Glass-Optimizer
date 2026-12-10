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

    private sealed class CursorPopupState
    {
        internal IReadOnlyList<CommunityCursorPack> Packs { get; set; } = Array.Empty<CommunityCursorPack>();
        internal string CurrentPackId { get; set; } = string.Empty;
        internal CommunityCursorRebuildState RebuildState { get; set; } = null!;
        internal bool Applied { get; set; }
        internal Grid Overlay { get; set; } = null!;
        internal Border Card { get; set; } = null!;
        internal Grid Root { get; set; } = null!;
        internal TextBox Search { get; set; } = null!;
        internal TextBlock CountText { get; set; } = null!;
        internal StackPanel CategoryRow { get; set; } = null!;
        internal ScrollViewer CategoryScroll { get; set; } = null!;
        internal StackPanel CardsHost { get; set; } = null!;
        internal ScrollViewer CardsScroll { get; set; } = null!;
        internal TextBlock Status { get; set; } = null!;
        internal Grid ActionBar { get; set; } = null!;
        internal TaskCompletionSource<bool> Completion { get; set; } = null!;
        internal bool Closed { get; set; }
        internal bool Applying { get; set; }
        internal System.Threading.CancellationTokenSource? ApplyCts { get; set; }
        internal Task? PendingApplyTask { get; set; }
        internal Button? PopupCloseButton { get; set; }
        internal Button? ApplyActionButton { get; set; }
        internal Button CloseActionButton { get; set; } = null!;
        internal SizeChangedEventHandler ResizeHandler { get; set; } = null!;
        internal System.Threading.CancellationTokenRegistration WindowCloseRegistration { get; set; }
        internal List<(string Category, Button Chip)> CategoryChips { get; set; } = new();
    }

    private static CursorPopupState CreateCursorPopupState()
    {
        var state = new CursorPopupState();
        state.Packs = CursorCommunityPackService.LoadBundledPacks();
        state.CurrentPackId = CursorCommunityPackService.CurrentCommunityPackId;
        state.RebuildState = new CommunityCursorRebuildState
        {
            SelectedPack = state.Packs.FirstOrDefault(p =>
                string.Equals(p.Id, state.CurrentPackId, StringComparison.OrdinalIgnoreCase)),
            SelectedCategory = "All",
        };
        state.Applied = false;
        return state;
    }

    private void CursorCloseDialog(CursorPopupState state, bool force = false)
    {
            if (state.Closed) return;
            state.Closed = true;
            if (state.Applying)
            {
                try { state.ApplyCts?.Cancel(); } catch { }
            }
            RootGrid.SizeChanged -= state.ResizeHandler;
            state.WindowCloseRegistration.Dispose();
            UnmountDialog(state.Overlay);
            state.Completion.TrySetResult(true);
    }

    private void BuildCursorPopupButtons(CursorPopupState state)
    {
        state.ApplyActionButton = null;

        // The nine category controls are independent of the current state.Search
        // query. Keep their WinUI instances stable while filtering cards; the
        // previous Rebuild recreated all nine buttons on every keystroke.
        state.CategoryChips = new System.Collections.Generic.List<(string Category, Button Chip)>();

        // Všechny packy jsou v jednom vertikálním scrollu; žádné stránkování,
        // které by zabíralo místo a schovávalo část knihovny.
        state.RebuildState.PrevButton = null;
        state.RebuildState.NextButton = null;

        state.Search.TextChanged += (_, _) =>
        {
            state.RebuildState.Page = 0;
            RebuildCommunityCursorCards(state.RebuildState, state.Packs, state.CategoryRow, state.CardsHost, state.CountText, state.Status, state.ApplyActionButton, state.Closed, state.Applying, state.CategoryChips, state.Search);
        };

        state.CloseActionButton = new Button
        {
            Name = "CursorClose",
            Content = "Zavřít",
            MinWidth = 118,
            Height = 36,
            Padding = new Thickness(18, 0, 18, 0),
            Background = _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush(),
            Foreground = TextPrimaryBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        BuildCursorPopupButtonsPhase(state);
    }

    private async Task CursorApplySelectedAsync(CursorPopupState state)
    {
            if (state.Closed || state.Applying) return;
            if (state.PendingApplyTask is { IsCompleted: false })
            {
                state.Status.Text = "Předchozí aplikování ještě doběhá, zkus to za chvíli.";
                return;
            }
            if (state.RebuildState.SelectedPack == null)
            {
                state.Status.Text = "Nejdřív vyber cursor pack.";
                return;
            }

            CommunityCursorPack packToApply = state.RebuildState.SelectedPack;
            state.Applying = true;
            state.Search.IsEnabled = false;
            state.CategoryScroll.IsEnabled = false;
            state.CardsScroll.IsEnabled = false;
            // Apply may touch Windows shell state, but the modal must never become a trap.
            // Keep both close controls active so X/Esc/Zavřít can cancel and dismiss immediately.
            state.ApplyActionButton.IsEnabled = false;
            state.CloseActionButton.IsEnabled = true;
            if (state.PopupCloseButton != null) state.PopupCloseButton.IsEnabled = true;
            state.Status.Text = "Aplikuji • " + packToApply.Name + "…";

            await CursorApplySelectedAsyncPhase(state, packToApply);
    }
}