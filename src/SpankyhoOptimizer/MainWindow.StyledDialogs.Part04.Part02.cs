using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Button StyledDialogButton(string text, bool primary, Func<Task> action)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = primary ? 118 : 104,
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            FontSize = 13,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = _darkTheme ? ThemeColor(241,241,241) : (primary ? OnAccentTextBrush() : TextPrimaryBrush()),
            Background = _darkTheme ? (primary ? DialogInnerStrongBrush() : DialogInnerSurfaceBrush()) : (primary ? ButtonVioletBrush() : ButtonVioletSoftBrush()),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(primary ? 1.4 : 1),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Medium,
            
        };
        ApplyMaterialButtonAppearance(b, primary);
        b.Height = 36;
        b.Padding = new Thickness(16, 0, 16, 0);
        b.CornerRadius = new CornerRadius(12);
        EnsureAccessibleButton(b, text);
        b.Translation = new System.Numerics.Vector3(0, 0, 0);


        return StyledDialogButtonPhase(text, action, b);
    }

    private StackPanel CreateDialogHeader(string title, string? subtitle = null, Brush? subtitleForeground = null)
    {
        var header = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 36, 0) };
        header.Children.Add(new TextBlock
        {
            Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
            header.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 13, Foreground = subtitleForeground ?? DialogSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap
            });
        return header;
    }

    private Grid CreateDialogLayout()
    {
        var grid = new Grid { RowSpacing = 14 };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return grid;
    }

    private ScrollViewer DialogScroll(UIElement content)
    {
        return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private StackPanel DialogActions()
    {
        return new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
    }

    private async Task<bool> ShowStyledConfirmAsync(string title, string message, string primaryText = "Použít", string secondaryText = "Zrušit", string? subtitle = null)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay = CreateDialogOverlay();
        var card = CreateDialogCard(560, 620, 640);
        var root = CreateDialogLayout();
        root.Children.Add(CreateDialogHeader(title, subtitle));
        var info = new TextBlock { Text = message, FontSize = 13, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        var scroll = DialogScroll(info); Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var actions = DialogActions();
        Task Finish(bool result) { UnmountDialog(overlay); tcs.TrySetResult(result); return Task.CompletedTask; }
        if (!string.IsNullOrWhiteSpace(secondaryText))
            actions.Children.Add(StyledDialogButton(secondaryText, false, () => Finish(false)));
        var primary = StyledDialogButton(primaryText, true, () => Finish(true));
        actions.Children.Add(primary);
        Grid.SetRow(actions, 2); root.Children.Add(actions);
        card.Child = root;
        MountDialog(overlay, card, () => { UnmountDialog(overlay); tcs.TrySetResult(false); });
        primary.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            () => primary.Focus(FocusState.Programmatic));
        return await tcs.Task;
    }

    private async Task ShowStyledInfoAsync(string title, string message, string buttonText = "OK")
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay = CreateDialogOverlay();
        var card = CreateDialogCard(560, 700);
        var root = CreateDialogLayout();
        root.Children.Add(CreateDialogHeader(title));
        var body = new TextBlock { Text = message, FontSize = 13, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        var scroll = DialogScroll(body); Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var actions = DialogActions();
        Task Finish()
        {
            UnmountDialog(overlay);
            tcs.TrySetResult(true);
            return Task.CompletedTask;
        }
        var primary = StyledDialogButton(
            string.IsNullOrWhiteSpace(buttonText) ? "Zavřít" : buttonText,
            true,
            Finish);
        actions.Children.Add(primary);
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        card.Child = root;
        MountDialog(overlay, card, () => { UnmountDialog(overlay); tcs.TrySetResult(true); });
        primary.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
            () => primary.Focus(FocusState.Programmatic));
        await tcs.Task;
    }

    private async Task ShowTweakApplyFailureAsync(IReadOnlyList<string> failures)
    {
        await ShowTweakApplyFailureAsyncPhase(failures);
    }
}
