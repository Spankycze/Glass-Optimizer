using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildAiRuntimeActionsTailPhase(Grid actions, AiActionSnapshot snapshot, AiThirdPartyFeedbackView[] feedback)
    {
        if (feedback.Length > 0)
        {
            actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var feedbackLabel = new TextBlock
            {
                Text = "AI programy • poslední výsledky (neprokazují příčinu): " +
                    string.Join("  |  ", feedback.Take(2).Select(x =>
                        $"{x.AppKey}: {x.Detail}")),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = TextSecondaryBrush()
            };
            Grid.SetColumnSpan(feedbackLabel, 2);
            Grid.SetRow(feedbackLabel, actions.RowDefinitions.Count - 1);
            actions.Children.Add(feedbackLabel);
        }

        if (snapshot.History.Length > 0)
        {
            AiSystemActionHistoryEntry latest = snapshot.History[^1];
            actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var latestText = new TextBlock
            {
                Text = $"Poslední zásah: {latest.Kind.ToUpperInvariant()} • {latest.Id} • {latest.Action} • {latest.TimestampUtc.ToLocalTime():g}",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = TextSecondaryBrush()
            };
            Grid.SetColumnSpan(latestText, 2);
            Grid.SetRow(latestText, actions.RowDefinitions.Count - 1);
            actions.Children.Add(latestText);
        }
    }
}
