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

    private sealed class CommunityCursorRebuildState
    {
        public CommunityCursorPack? SelectedPack;
        public Button? SelectedCard;
        public string SelectedCategory = "All";
        public int Page;
        public bool HasRenderedResults;
        public string? RenderedCategory;
        public string[] RenderedPackIds = Array.Empty<string>();
        public Button? PrevButton;
        public Button? NextButton;
    }

    private (Grid Overlay, Border Card, Grid Root, TextBox Search, TextBlock CountText, StackPanel CategoryRow, ScrollViewer CategoryScroll, StackPanel CardsHost, ScrollViewer CardsScroll, TextBlock Status, Grid ActionBar) BuildCommunityCursorShell(CommunityCursorPack? selectedPack)
    {
        var overlay = CreateDialogOverlay();
        overlay.Tag = "CommunityCursorModal";
        // Use the shared glass scrim so this modal cannot drift back to a black wall.
        overlay.Background = GlassOverlayBrush(78);
        var card = CreateDialogCard(560, 760);
        var root = new Grid
        {
            RowSpacing = 12,
            Height = Math.Max(240, card.MaxHeight - 50)
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = CreateDialogHeader("Kurzory", "Vyber cursor pack s náhledem a použij ho ve Windows.");
        header.Name = "CursorHeader";
        root.Children.Add(header);
        var tools = new Grid { Name = "CursorSearch", ColumnSpacing = 12 };
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var search = new TextBox
        {
            Name = "CursorQuery", MinWidth = 160,
            PlaceholderText = "Hledat cursor pack...",
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 7, 14, 7),
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush()
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search, "Hledat cursor pack nebo autora");
        tools.Children.Add(search);
        var countText = new TextBlock
        {
            Name = "CursorCount",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = TextSecondaryBrush(),
            FontSize = 10.5,
            MinWidth = 90
        };
        Grid.SetColumn(countText, 1);
        tools.Children.Add(countText);


        var categoryRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var categoryScroll = new ScrollViewer
        {
            Name = "CursorCategories",
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            Content = categoryRow
        };
        Grid.SetRow(categoryScroll, 2);
        root.Children.Add(categoryScroll);

        var cardsHost = new StackPanel { Spacing = 10 };
        var cardsScroll = new ScrollViewer
        {
            Name = "CursorCards",
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = cardsHost
        };
        Grid.SetRow(cardsScroll, 3);
        root.Children.Add(cardsScroll);

        var status = new TextBlock
        {
            Text = selectedPack == null ? "Vyber cursor pack." : "Vybráno • " + selectedPack.Name,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 4, 2, 0)
        };
        var actionBar = new Grid
        {
            Name = "CursorActions",
            RowSpacing = 10,
            ColumnSpacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        actionBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actionBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumnSpan(status, 3);
        actionBar.Children.Add(status);
        Grid.SetRow(actionBar, 4);

        Grid.SetRow(tools, 1);
        root.Children.Add(tools);
        root.Children.Add(actionBar);


        card.Child = root;
        return (overlay, card, root, search, countText, categoryRow, categoryScroll, cardsHost, cardsScroll, status, actionBar);
    }

    private void RebuildCommunityCursorCards(CommunityCursorRebuildState state, IReadOnlyList<CommunityCursorPack> packs, StackPanel categoryRow, StackPanel cardsHost, TextBlock countText, TextBlock status, Button? applyActionButton, bool closed, bool applying, System.Collections.Generic.List<(string Category, Button Chip)> categoryChips, TextBox search)
    {
        if (RebuildCommunityCursorChipsPhase(state, packs, categoryRow, cardsHost, countText, status, applyActionButton, closed, applying, categoryChips, search)) return;
        var (filterHandled, visible, visibleIds, filtered) = RebuildCommunityCursorFilterPhase(state, packs, countText, search, categoryChips);
        if (filterHandled) return;
        RebuildCommunityCursorCardsPhase(state, visible, visibleIds, filtered, cardsHost, countText, status, applyActionButton, closed, applying);
    }
}


