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
        ApplyMaterialButtonAppearance(state.CloseActionButton);
        state.CloseActionButton.Padding = new Thickness(16, 0, 16, 0);
        state.CloseActionButton.CornerRadius = new CornerRadius(12);
        state.CloseActionButton.Click += (_, _) =>
        {
            LogService.Info("cursor", "COMMUNITY_CLOSE_CLICK");
            try
            {
                CursorCloseDialog(state);
                LogService.Info("cursor", "COMMUNITY_CLOSE_OK");
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", "COMMUNITY_CLOSE_HIDE_FAIL", ex);
            }
        };
        EnsureAccessibleButton(state.CloseActionButton, "Zavřít knihovnu kurzorů");
        Grid.SetColumn(state.CloseActionButton, 1);
        Grid.SetRow(state.CloseActionButton, 1);
        state.ActionBar.Children.Add(state.CloseActionButton);

        state.ApplyActionButton = new Button
        {
            Content = "Použít vybraný",
            MinWidth = 170,
            Height = 36,
            Padding = new Thickness(18, 0, 18, 0),
            Background = AccentBrush(),
            Foreground = ThemeColor(255, 255, 255),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = state.RebuildState.SelectedPack != null
        };
        ApplyMaterialButtonAppearance(state.ApplyActionButton, true);
        state.ApplyActionButton.Padding = new Thickness(16, 0, 16, 0);
        state.ApplyActionButton.CornerRadius = new CornerRadius(12);
        state.ApplyActionButton.Click += (_, _) => _ = CursorApplySelectedAsync(state);
        EnsureAccessibleButton(state.ApplyActionButton, "Použít vybraný cursor pack");
        Grid.SetColumn(state.ApplyActionButton, 2);
        Grid.SetRow(state.ApplyActionButton, 1);
        state.ActionBar.Children.Add(state.ApplyActionButton);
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

            try
            {
                LogService.Info("cursor", $"COMMUNITY_APPLY_START id={packToApply.Id} name={packToApply.Name}");
                state.ApplyCts?.Dispose();
                state.ApplyCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
                System.Threading.CancellationToken applyToken = state.ApplyCts.Token;
                Task applyTask = Task.Run(() => CursorCommunityPackService.Apply(packToApply), applyToken);
                state.PendingApplyTask = applyTask;
                await applyTask.WaitAsync(TimeSpan.FromSeconds(8), applyToken);

                applyToken.ThrowIfCancellationRequested();
                if (state.Closed) return;
                LogService.Info("cursor", $"COMMUNITY_APPLY_OK id={packToApply.Id} name={packToApply.Name}");
                _cursorStatusText = "Aktivováno: " + packToApply.Name;
                state.Status.Text = "Aktivováno • " + packToApply.Name;
                state.Applied = true;
                state.Applying = false;
                CursorCloseDialog(state);
            }
            catch (OperationCanceledException)
            {
                if (!state.Closed)
                    state.Status.Text = "Aplikování zrušeno.";
            }
            catch (TimeoutException ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_TIMEOUT id={packToApply.Id} name={packToApply.Name}", ex);
                try { state.ApplyCts?.Cancel(); } catch { }
                if (!state.Closed)
                    state.Status.Text = "Aplikování trvalo příliš dlouho. Můžeš zkusit pack znovu.";
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_FAIL id={packToApply.Id} name={packToApply.Name}", ex);
                if (!state.Closed) state.Status.Text = "Apply selhal • " + ex.Message;
            }
            finally
            {
                state.Applying = false;
                state.ApplyCts?.Dispose();
                state.ApplyCts = null;
                if (!state.Closed)
                {
                    state.Search.IsEnabled = true;
                    state.CategoryScroll.IsEnabled = true;
                    state.CardsScroll.IsEnabled = true;
                    state.ApplyActionButton.IsEnabled = state.RebuildState.SelectedPack != null;
                    state.CloseActionButton.IsEnabled = true;
                    if (state.PopupCloseButton != null) state.PopupCloseButton.IsEnabled = true;
                }
            }
    }
}

