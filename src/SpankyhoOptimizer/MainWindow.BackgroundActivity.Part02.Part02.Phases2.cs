using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildBackgroundRenderCards(BackgroundRenderState render)
    {
        // Manual process/render.Startup actions also require this exact snapshot
        // after the user confirmation dialog. A newer scan invalidates the
        // old card's process count and render.Startup inventory.
        int renderedScan = render.Host.Tag is int scan ? scan : -1;
        foreach (var state in render.States)
        {
            var card = BuildBackgroundRenderCardHead(render, state, renderedScan);
            BuildBackgroundRenderCardActions(render, state, card, renderedScan);
            render.Host.Children.Add(new Border
            {
                Tag = state,
                Visibility = render.ShowRunningOnly && state.ProcessCount == 0
                    ? Visibility.Collapsed : Visibility.Visible,
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Child = card
            });
        }
    }
}

