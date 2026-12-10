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

    private void RebuildCommunityCursorCardsPhasePhase(CommunityCursorRebuildState state, CommunityCursorPack[] visible, CommunityCursorPack[] filtered, StackPanel cardsHost, TextBlock countText, TextBlock status, Button? applyActionButton, bool closed, bool applying, StackPanel row, int index)
    {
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
