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

        var packs = CursorCommunityPackService.LoadBundledPacks();
        string currentPackId = CursorCommunityPackService.CurrentCommunityPackId;
        var rebuildState = new CommunityCursorRebuildState
        {
            SelectedPack = packs.FirstOrDefault(p =>
                string.Equals(p.Id, currentPackId, StringComparison.OrdinalIgnoreCase)),
            SelectedCategory = "All",
        };
        bool applied = false;

        (var overlay, var card, var root, var search, var countText, var categoryRow, var categoryScroll, var cardsHost, var cardsScroll, var status, var actionBar) = BuildCommunityCursorShell(rebuildState.SelectedPack);
        var completion = new TaskCompletionSource<bool>();
        bool closed = false;
        bool applying = false;
        System.Threading.CancellationTokenSource? applyCts = null;
        // Apply is synchronous registry work; cancel/timeout only stops waiting, so block overlap until it ends.
        Task? pendingApplyTask = null;
        Button? popupCloseButton = null;
        SizeChangedEventHandler resizeHandler = (_, _) =>
        {
            // Resize can fire several times for the same effective modal
            // geometry. Avoid redundant dependency-property writes that force
            // another WinUI measure/arrange pass while the user drags a window.
            double maxHeight = DialogMaxHeight(760);
            if (Math.Abs(card.MaxHeight - maxHeight) > .1)
                card.MaxHeight = maxHeight;
            double contentHeight = Math.Max(240, maxHeight - 50);
            if (double.IsNaN(root.Height) || Math.Abs(root.Height - contentHeight) > .1)
                root.Height = contentHeight;
            if (overlay.Children.FirstOrDefault() is Grid host)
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
        System.Threading.CancellationTokenRegistration windowCloseRegistration = default;
        void CloseDialog(bool force = false)
        {
            if (closed) return;
            closed = true;
            if (applying)
            {
                try { applyCts?.Cancel(); } catch { }
            }
            RootGrid.SizeChanged -= resizeHandler;
            windowCloseRegistration.Dispose();
            UnmountDialog(overlay);
            completion.TrySetResult(true);
        }
        void RequestClose() => CloseDialog();
        _communityCursorDialog = overlay;
        _closeCommunityCursorDialog = RequestClose;
        windowCloseRegistration = _windowLifetimeCts.Token.Register(() =>
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => CloseDialog(force: true));
        });
        Button? applyActionButton = null;

        // The nine category controls are independent of the current search
        // query. Keep their WinUI instances stable while filtering cards; the
        // previous Rebuild recreated all nine buttons on every keystroke.
        var categoryChips = new System.Collections.Generic.List<(string Category, Button Chip)>();

        // Všechny packy jsou v jednom vertikálním scrollu; žádné stránkování,
        // které by zabíralo místo a schovávalo část knihovny.
        rebuildState.PrevButton = null;
        rebuildState.NextButton = null;

        search.TextChanged += (_, _) =>
        {
            rebuildState.Page = 0;
            RebuildCommunityCursorCards(rebuildState, packs, categoryRow, cardsHost, countText, status, applyActionButton, closed, applying, categoryChips, search);
        };

        var closeActionButton = new Button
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
        ApplyMaterialButtonAppearance(closeActionButton);
        closeActionButton.Padding = new Thickness(16, 0, 16, 0);
        closeActionButton.CornerRadius = new CornerRadius(12);
        closeActionButton.Click += (_, _) =>
        {
            LogService.Info("cursor", "COMMUNITY_CLOSE_CLICK");
            try
            {
                CloseDialog();
                LogService.Info("cursor", "COMMUNITY_CLOSE_OK");
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", "COMMUNITY_CLOSE_HIDE_FAIL", ex);
            }
        };
        EnsureAccessibleButton(closeActionButton, "Zavřít knihovnu kurzorů");
        Grid.SetColumn(closeActionButton, 1);
        Grid.SetRow(closeActionButton, 1);
        actionBar.Children.Add(closeActionButton);

        applyActionButton = new Button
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
            IsEnabled = rebuildState.SelectedPack != null
        };
        ApplyMaterialButtonAppearance(applyActionButton, true);
        applyActionButton.Padding = new Thickness(16, 0, 16, 0);
        applyActionButton.CornerRadius = new CornerRadius(12);
        async Task ApplySelectedCursorAsync()
        {
            if (closed || applying) return;
            if (pendingApplyTask is { IsCompleted: false })
            {
                status.Text = "Předchozí aplikování ještě doběhá, zkus to za chvíli.";
                return;
            }
            if (rebuildState.SelectedPack == null)
            {
                status.Text = "Nejdřív vyber cursor pack.";
                return;
            }

            CommunityCursorPack packToApply = rebuildState.SelectedPack;
            applying = true;
            search.IsEnabled = false;
            categoryScroll.IsEnabled = false;
            cardsScroll.IsEnabled = false;
            // Apply may touch Windows shell state, but the modal must never become a trap.
            // Keep both close controls active so X/Esc/Zavřít can cancel and dismiss immediately.
            applyActionButton.IsEnabled = false;
            closeActionButton.IsEnabled = true;
            if (popupCloseButton != null) popupCloseButton.IsEnabled = true;
            status.Text = "Aplikuji • " + packToApply.Name + "…";

            try
            {
                LogService.Info("cursor", $"COMMUNITY_APPLY_START id={packToApply.Id} name={packToApply.Name}");
                applyCts?.Dispose();
                applyCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
                System.Threading.CancellationToken applyToken = applyCts.Token;
                Task applyTask = Task.Run(() => CursorCommunityPackService.Apply(packToApply), applyToken);
                pendingApplyTask = applyTask;
                await applyTask.WaitAsync(TimeSpan.FromSeconds(8), applyToken);

                applyToken.ThrowIfCancellationRequested();
                if (closed) return;
                LogService.Info("cursor", $"COMMUNITY_APPLY_OK id={packToApply.Id} name={packToApply.Name}");
                _cursorStatusText = "Aktivováno: " + packToApply.Name;
                status.Text = "Aktivováno • " + packToApply.Name;
                applied = true;
                applying = false;
                CloseDialog();
            }
            catch (OperationCanceledException)
            {
                if (!closed)
                    status.Text = "Aplikování zrušeno.";
            }
            catch (TimeoutException ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_TIMEOUT id={packToApply.Id} name={packToApply.Name}", ex);
                try { applyCts?.Cancel(); } catch { }
                if (!closed)
                    status.Text = "Aplikování trvalo příliš dlouho. Můžeš zkusit pack znovu.";
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_FAIL id={packToApply.Id} name={packToApply.Name}", ex);
                if (!closed) status.Text = "Apply selhal • " + ex.Message;
            }
            finally
            {
                applying = false;
                applyCts?.Dispose();
                applyCts = null;
                if (!closed)
                {
                    search.IsEnabled = true;
                    categoryScroll.IsEnabled = true;
                    cardsScroll.IsEnabled = true;
                    applyActionButton.IsEnabled = rebuildState.SelectedPack != null;
                    closeActionButton.IsEnabled = true;
                    if (popupCloseButton != null) popupCloseButton.IsEnabled = true;
                }
            }
        }
        applyActionButton.Click += (_, _) => _ = ApplySelectedCursorAsync();
        EnsureAccessibleButton(applyActionButton, "Použít vybraný cursor pack");
        Grid.SetColumn(applyActionButton, 2);
        Grid.SetRow(applyActionButton, 1);
        actionBar.Children.Add(applyActionButton);

        RebuildCommunityCursorCards(rebuildState, packs, categoryRow, cardsHost, countText, status, applyActionButton, closed, applying, categoryChips, search);

        try
        {
            popupCloseButton = MountDialog(overlay, card, RequestClose);
            RootGrid.SizeChanged += resizeHandler;
            await completion.Task;
        }
        finally
        {
            CloseDialog();
            if (ReferenceEquals(_communityCursorDialog, overlay))
            {
                _communityCursorDialog = null;
                _closeCommunityCursorDialog = null;
            }
        }

        if (applied)
            BuildCursorPageRefresh();
    }
}


