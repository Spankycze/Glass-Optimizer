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

    private bool RebuildCommunityCursorChipsPhase(CommunityCursorRebuildState state, IReadOnlyList<CommunityCursorPack> packs, StackPanel categoryRow, StackPanel cardsHost, TextBlock countText, TextBlock status, Button? applyActionButton, bool closed, bool applying, System.Collections.Generic.List<(string Category, Button Chip)> categoryChips, TextBox search)
    {
        if (closed || applying) return true;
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
        return false;
    }

    private (bool Handled, CommunityCursorPack[] Visible, string[] VisibleIds, CommunityCursorPack[] Filtered) RebuildCommunityCursorFilterPhase(CommunityCursorRebuildState state, IReadOnlyList<CommunityCursorPack> packs, TextBlock countText, TextBox search, System.Collections.Generic.List<(string Category, Button Chip)> categoryChips)
    {
        const int PageSize = 1000;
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
            return (true, visible, visibleIds, filtered);
        return (false, visible, visibleIds, filtered);
    }

    private void RebuildCommunityCursorCardsPhase(CommunityCursorRebuildState state, CommunityCursorPack[] visible, string[] visibleIds, CommunityCursorPack[] filtered, StackPanel cardsHost, TextBlock countText, TextBlock status, Button? applyActionButton, bool closed, bool applying)
    {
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

