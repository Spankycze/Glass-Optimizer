using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border BuildWorkspaceSurfacePhase(string title, string subtitle, UIElement content)
    {
        // Every section uses the same compact title -> one-line purpose -> action
        // hierarchy; explanatory text must not be hidden exclusively in a tooltip.
        var header = new StackPanel { Spacing = 2 };
        var heading = new TextBlock
        {
            Tag = "workspace-heading", Text = title, FontSize = 15.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        };
        header.Children.Add(heading);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var summary = new TextBlock
            {
                Tag = "workspace-subtitle", Text = subtitle, FontSize = 11.5,
                Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.NoWrap,
                MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTipService.SetToolTip(summary, subtitle);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(summary, subtitle);
            header.Children.Add(summary);
        }
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(header);
        body.Children.Add(content);
        return new Border
        {
            Tag = "workspace-surface",
            Background = UseGlassChrome ? GlassPanelBrush() : null,
            CornerRadius = new CornerRadius(UseGlassChrome ? 16 : 0),
            BorderBrush = _darkTheme ? GlassBorderBrush() : SectionBorderBrush(),
            BorderThickness = UseGlassChrome ? new Thickness(1) : new Thickness(0,0,0,1),
            Padding = UseGlassChrome ? new Thickness(16,13,16,13) : new Thickness(0,7,0,12),
            Margin = new Thickness(0,0,0,10),
            Child = body
        };
    }
}

