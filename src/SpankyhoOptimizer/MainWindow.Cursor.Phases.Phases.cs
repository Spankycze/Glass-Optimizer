using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildCursorPacksPhasePhase(CursorPageState state)
    {
        foreach (CommunityCursorPack pack in state.Packs)
        {
            var rowGrid = new Grid { ColumnSpacing = 12 };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var previews = CursorBuildPreviewRow(pack);
            Grid.SetColumn(previews, 0);
            rowGrid.Children.Add(previews);

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = pack.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            info.Children.Add(new TextBlock
            {
                Text = pack.Category + " • " + pack.Author,
                FontSize = 10.5,
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            if (pack.IsAnimated)
            {
                info.Children.Add(new TextBlock
                {
                    Text = pack.AnimatedRoleCount >= 15
                        ? $"ANIMOVANÝ • {pack.AnimatedRoleCount} animovaných slotů"
                        : $"ČÁSTEČNĚ ANIMOVANÝ • {pack.AnimatedRoleCount} animace",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiBrush("SpankySuccessBrush")
                });
            }
            Grid.SetColumn(info, 1);
            rowGrid.Children.Add(info);

            var apply = QuickButton("POUŽÍT", () => Task.CompletedTask);
            apply.MinWidth = 96;
            apply.HorizontalAlignment = HorizontalAlignment.Right;
            apply.VerticalAlignment = VerticalAlignment.Center;
            apply.IsEnabled = !_cursorApplyInProgress;
            apply.Click += (_, _) => _ = CursorApplyPackAsync(state, pack, apply);
            Grid.SetColumn(apply, 2);
            rowGrid.Children.Add(apply);

            state.Body.Children.Add(new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Child = rowGrid
            });
        }

        state.Body.Children.Add(QuickButton("Obnovit aktivní pack", () => CursorRefreshDetectedPackAsync(state)));
        ContentStack.Children.Add(BuildSectionSurface(
            "cursor",
            "Cursor library",
            "Náhledy a aplikace cursor packů",
            state.Body));
    }
}
