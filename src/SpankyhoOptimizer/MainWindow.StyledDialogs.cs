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
    private readonly Dictionary<Grid, WeakReference<Control>> _dialogFocusRestore = new();
    private readonly Dictionary<Grid, FrameworkElement> _dialogMotionCards = new();

    private double DialogMaxHeight(double cap = 720)
    {
        double available = RootGrid?.ActualHeight ?? 0;
        if (available <= 0) return Math.Min(cap, 680);
        return Math.Max(300, Math.Min(cap, available - 48));
    }

    private static Brush DialogSecondaryTextBrush()
        => _darkTheme ? ThemeColor(196,202,212) : TextSecondaryBrush();

    private static Brush? _dialogModalCardBrush;
    private static Brush? _dialogModalBodyBrush;

    private static Brush DialogBodyBrush()
        => _darkTheme ? (_dialogModalBodyBrush ??= GlassSurfaceElevatedBrush()) : SurfaceAltBrush();

    private static Brush DialogModalCardBrush()
        => _darkTheme ? (_dialogModalCardBrush ??= new AcrylicBrush
        {
            TintColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
            TintOpacity = 0,
            TintLuminosityOpacity = 0,
            FallbackColor = Windows.UI.Color.FromArgb(64, 255, 255, 255)
        }) : SectionCardBackgroundBrush();

    private static Brush DialogNeutralBorderBrush()
        => _darkTheme ? GlassEdgeBrush() : BorderThemeBrush();

    private static Brush DialogNeutralHoverBorderBrush()
        => _darkTheme ? GlassBlueEdgeBrush() : BorderThemeBrush();

    private static Brush DialogInnerSurfaceBrush()
        => _darkTheme ? GlassDialogInnerSurfaceBrush() : SurfaceAltBrush();

    private static Brush DialogInnerStrongBrush()
        => _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush();

    private Grid CreateDialogOverlay(int zIndex = 30000, byte alpha = 72)
    {
        var overlay = new Grid
        {
            Background = _darkTheme ? GlassOverlayBrush(alpha) : DialogOverlayBrush(alpha),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Grid.SetRow(overlay, 0);
        Grid.SetRowSpan(overlay, Math.Max(1, RootGrid?.RowDefinitions.Count ?? 1));
        Grid.SetColumn(overlay, 0);
        Grid.SetColumnSpan(overlay, Math.Max(1, RootGrid?.ColumnDefinitions.Count ?? 1));
        Canvas.SetZIndex(overlay, zIndex);
        return overlay;
    }

    private Border CreateDialogCard(double width, double maxHeight = 720, double? maxWidth = null, float z = 32)
    {
        double availableWidth = RootGrid?.ActualWidth ?? 0;
        double maxAllowed = availableWidth > 0 ? Math.Max(320, availableWidth - 48) : double.MaxValue;
        double preferredMax = Math.Max(width, maxWidth ?? width);
        double resolvedWidth = Math.Min(maxAllowed, preferredMax);
        double resolvedMaxHeight = DialogMaxHeight(maxHeight);
        double resolvedMinHeight = Math.Min(resolvedMaxHeight, 180);

        var card = new Border
        {
            Width = resolvedWidth,
            MaxWidth = resolvedWidth,
            MinHeight = resolvedMinHeight,
            MaxHeight = resolvedMaxHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = DialogModalCardBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(_darkTheme ? 20 : 10),
            Padding = new Thickness(22),
            Shadow = _darkTheme ? new ThemeShadow() : null
        };
        card.Translation = new System.Numerics.Vector3(0, 0, z);
        return card;
    }

    internal void ValidateDialogLayoutSmoke()
    {
        var overlay = CreateDialogOverlay();
        int expectedRows = Math.Max(1, RootGrid.RowDefinitions.Count);
        if (Grid.GetRow(overlay) != 0 || Grid.GetRowSpan(overlay) != expectedRows)
            throw new InvalidOperationException($"Dialog overlay span invalid: row={Grid.GetRow(overlay)} span={Grid.GetRowSpan(overlay)} expected={expectedRows}.");
        if (overlay.Background is not SolidColorBrush scrim || scrim.Color.A != 72)
            throw new InvalidOperationException("Dialog overlay must dim the underlying page without hiding it.");
        var card = CreateDialogCard(760, 720, 860);
        if (card.MinHeight <= 0 || card.MaxHeight < card.MinHeight)
            throw new InvalidOperationException($"Dialog height invalid: min={card.MinHeight} max={card.MaxHeight}.");
        if (_darkTheme && (card.Background is not AcrylicBrush acrylic ||
            acrylic.TintOpacity != 0 || acrylic.TintLuminosityOpacity != 0 || acrylic.FallbackColor.A > 96))
            throw new InvalidOperationException("Dialog must blur the app background without adding a dark tint.");
        if (_darkTheme && card.BorderBrush == null)
            throw new InvalidOperationException("Dark glass dialog border is missing.");
        double maxAllowed = Math.Max(320, RootGrid.ActualWidth - 48);
        if (card.Width > maxAllowed + 0.5 || card.Width < Math.Min(760, maxAllowed) - 0.5)
            throw new InvalidOperationException($"Dialog width invalid: width={card.Width} root={RootGrid.ActualWidth}.");
        LogService.Info("regression", $"DIALOG_LAYOUT_OK width={card.Width:0} minH={card.MinHeight:0} maxH={card.MaxHeight:0} rowSpan={Grid.GetRowSpan(overlay)} neutralBorder=true");
    }

    private Button? MountDialog(Grid overlay, Border card, Action? escapeAction = null)
    {
        return MountDialogPhase(overlay, card, escapeAction);
    }


}
