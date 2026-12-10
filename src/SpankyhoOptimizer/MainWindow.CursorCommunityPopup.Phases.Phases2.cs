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

    private void BuildCursorPopupButtonsPhase(CursorPopupState state)
    {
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
}
