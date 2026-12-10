using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildDnsApplyPanelPhase(DnsBenchmarkPopupState state, TextBlock applyLabel)
    {
        state.ApplyPreview.Child = state.ApplyPreviewText;

        state.AppliedState = new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Visibility = Visibility.Collapsed
        };
        var appliedStateStack = new StackPanel { Spacing = 4 };
        state.AppliedStateTitle = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };
        state.AppliedStateDetails = new TextBlock
        {
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        appliedStateStack.Children.Add(state.AppliedStateTitle);
        appliedStateStack.Children.Add(state.AppliedStateDetails);
        state.AppliedState.Child = appliedStateStack;

        state.ApplyPanel.Children.Add(applyLabel);
        state.ApplyPanel.Children.Add(state.ResolverPicker);
        state.ApplyPanel.Children.Add(state.ApplyPreview);
        state.ApplyPanel.Children.Add(state.AppliedState);
        state.Root.Children.Add(state.ApplyPanel);
    }
}
