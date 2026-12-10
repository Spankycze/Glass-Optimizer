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
        const int PageSize = 1000;
        if (closed || applying) return;
        if (categoryChips.Count == 0)
        {
            foreach (string category in CommunityCursorCategories)
            {
                var chip = QuickButton(category, () =>
                {
                    state.SelectedCategory = category;
                    state.Page = 0;
                    RebuildCommunityCursorCards(state, packs, categoryRow, cardsHost, countText, status, applyActionButton, closed, applying, categoryChips, search);
                    return Task.CompletedTask;
                });
                ApplyMaterialButtonAppearance(chip);
                chip.CornerRadius = new CornerRadius(18);
                chip.Padding = new Thickness(14, 4, 14, 4);
                categoryRow.Children.Add(chip);
                categoryChips.Add((category, chip));
            }
        }

        if (!string.Equals(state.RenderedCategory, state.SelectedCategory, StringComparison.Ordinal))
        {
            foreach (var (category, chip) in categoryChips)
            {
                // A category switch updates the visual selection in place;
                // text edits do not touch these controls or their brushes.
                ApplyMaterialButtonAppearance(chip);
                chip.CornerRadius = new CornerRadius(18);
                chip.Padding = new Thickness(14, 4, 14, 4);
                if (state.SelectedCategory == category)
                {
                    chip.Background = GlassNavigationBrush();
                    chip.BorderBrush = GlassBlueEdgeBrush();
                }
            }
            state.RenderedCategory = state.SelectedCategory;
        }

        string query = search.Text?.Trim() ?? string.Empty;
        var filtered = packs.Where(p =>
                (state.SelectedCategory == "All" ||
                 (state.SelectedCategory == "Animated"
                    ? p.IsAnimated
                    : p.Category.Equals(state.SelectedCategory, StringComparison.OrdinalIgnoreCase))) &&
                (query.Length == 0 ||
                 p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 p.Author.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        int pageCount = Math.Max(1, (filtered.Length + PageSize - 1) / PageSize);
        state.Page = Math.Clamp(state.Page, 0, pageCount - 1);
        var visible = filtered.Skip(state.Page * PageSize).Take(PageSize).ToArray();

        countText.Text = $"{filtered.Length} packů kurzorů";
        if (state.PrevButton != null) state.PrevButton.IsEnabled = state.Page > 0;
        if (state.NextButton != null) state.NextButton.IsEnabled = state.Page < pageCount - 1;

        // Incremental search commonly produces the same visible results
        // (especially after the first no-match character). Rebuilding
        // identical preview cards forces redundant XAML layout and image
        // decode. Update the count/category above but retain the cards
        // whenever their ordered identities are unchanged.
        string[] visibleIds = visible.Select(p => p.Id).ToArray();
        if (state.HasRenderedResults &&
            state.RenderedPackIds.SequenceEqual(visibleIds, StringComparer.OrdinalIgnoreCase))
            return;
        state.RenderedPackIds = visibleIds;
        state.HasRenderedResults = true;

        cardsHost.Children.Clear();
        state.SelectedCard = null;
        StackPanel row = NewCursorSkinRow();
        int index = 0;

        foreach (CommunityCursorPack pack in visible)
        {
            var cardButton = BuildCommunityCursorCard(pack, countText, (picked, pickedButton) =>
            {
                if (closed || applying) return;
                state.SelectedPack = picked;

                if (state.SelectedCard != null)
                {
                    state.SelectedCard.BorderBrush = DialogNeutralBorderBrush();
                    state.SelectedCard.Background = DialogInnerSurfaceBrush();
                    state.SelectedCard.BorderThickness = new Thickness(1);
                }

                state.SelectedCard = pickedButton;
                state.SelectedCard.BorderBrush = AccentBrush();
                state.SelectedCard.Background = AccentSoftBrush();
                state.SelectedCard.BorderThickness = new Thickness(1.6);

                status.Text = "Vybráno • " + picked.Name;
                if (applyActionButton != null)
                    applyActionButton.IsEnabled = true;
            });

            if (state.SelectedPack != null &&
                string.Equals(state.SelectedPack.Id, pack.Id, StringComparison.OrdinalIgnoreCase))
            {
                state.SelectedCard = cardButton;
                cardButton.BorderBrush = AccentBrush();
                cardButton.Background = AccentSoftBrush();
                cardButton.BorderThickness = new Thickness(1.6);
            }

            row.Children.Add(cardButton);
            index++;
            if (index % 2 == 0)
            {
                cardsHost.Children.Add(row);
                row = NewCursorSkinRow();
            }
        }

        if (row.Children.Count > 0)
            cardsHost.Children.Add(row);

        if (filtered.Length == 0)
        {
            cardsHost.Children.Add(new TextBlock
            {
                Text = "Nic nenalezeno.",
                Foreground = TextSecondaryBrush(),
                Margin = new Thickness(4, 14, 0, 0)
            });
        }

        if (applyActionButton != null)
            applyActionButton.IsEnabled = state.SelectedPack != null;
    }
}


