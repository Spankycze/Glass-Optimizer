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

    private Button? MountDialogPhase(Grid overlay, Border card, Action? escapeAction = null)
    {
        if (RootGrid.XamlRoot != null &&
            FocusManager.GetFocusedElement(RootGrid.XamlRoot) is Control previous &&
            previous.IsEnabled &&
            previous.Visibility == Visibility.Visible)
        {
            _dialogFocusRestore[overlay] = new WeakReference<Control>(previous);
        }

        overlay.Unloaded += (_, _) => _dialogFocusRestore.Remove(overlay);

        Button? close = null;
        if (escapeAction != null)
        {
            var esc = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
            esc.Invoked += (_, e) => { e.Handled = true; escapeAction(); };
            overlay.KeyboardAccelerators.Add(esc);

            var host = new Grid
            {
                Width = card.Width,
                MaxWidth = card.MaxWidth,
                MaxHeight = card.MaxHeight,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TabFocusNavigation = KeyboardNavigationMode.Cycle
            };

            card.Width = double.NaN;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.Translation = new System.Numerics.Vector3(0, 0, 30);
            host.Children.Add(card);
            close = new Button
            {
                Width = 32,
                Height = 32,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 12, 12, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Background = _darkTheme ? ThemeColor(54, 18, 26, 36) : SurfaceAltBrush(),
                BorderBrush = DialogNeutralBorderBrush(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Opacity = 1,
                Content = new FontIcon { Glyph = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 11.5, Foreground = TextPrimaryBrush() }
            };
            ToolTipService.SetToolTip(close, "Zavřít");
            EnsureAccessibleButton(close, "Zavřít dialog");
            close.Translation = new System.Numerics.Vector3(0, 0, 38);
            // Neutral close button uses color feedback without scaling.
            close.PointerEntered += (_, _) => { close.Background = DialogBodyBrush(); close.BorderBrush = DialogNeutralHoverBorderBrush(); close.Opacity = 1; };
            close.PointerExited += (_, _) => { close.Background = DialogInnerSurfaceBrush(); close.BorderBrush = DialogNeutralBorderBrush(); close.Opacity = 1; };
            close.Click += (_, _) => escapeAction();
            Canvas.SetZIndex(close, 10);
            host.Children.Add(close);
            overlay.Children.Add(host);
            close.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                () => close.Focus(FocusState.Programmatic));
        }
        else overlay.Children.Add(card);
        _dialogMotionCards[overlay] = card;
        RootGrid.Children.Add(overlay);
        overlay.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            AttachIosMotionTree(card);
            AnimateDialogIn(overlay, card);
        });
        return close;
    }
}

