using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildNicAdvancedCardShellPhase(NicAdvancedCardState state)
    {
        state.SwitchKnob = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = ThemeColor(252, 252, 255),
            HorizontalAlignment = state.CurrentState == true ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(1)
        };
        var switchVisual = new Grid { Width = 44, Height = 22 };
        switchVisual.Children.Add(state.SwitchTrack);
        switchVisual.Children.Add(state.SwitchKnob);
        state.SwitchButton = new Button
        {
            Content = switchVisual,
            Padding = new Thickness(0),
            MinWidth = 44,
            MinHeight = 22,
            Width = 44,
            Height = 22,
            Background = null,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        // This Button is a transparent HIT TARGET around a custom 44x22 switch,
        // not an action button. Prevent global blue Button visual-state resources
        // from covering the glass track during hover/press.
        foreach (string visualState in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            state.SwitchButton.Resources["ButtonBackground" + visualState] = ThemeColor(0, 0, 0, 0);
            state.SwitchButton.Resources["ButtonBorderBrush" + visualState] = ThemeColor(0, 0, 0, 0);
        }
        ToolTipService.SetToolTip(state.SwitchButton, state.Title);
        EnsureAccessibleButton(state.SwitchButton, state.Title);
    }
}
