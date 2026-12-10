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

    private Task BuildAiSystemRuntimePageAsyncPhase(CancellationToken token, StackPanel heroActions)
    {
        ContentStack.Children.Add(BuildModernSectionHero(
            "ai-runtime",
            "AI System Runtime",
            "Přehled, řízení a ochrana na jedné stránce.",
            "AI RUNTIME",
            "PŘEHLED • SPRÁVA WINDOWS • CLOUD • OCHRANA",
            heroActions));

        var bodyHost = new StackPanel { Spacing = ContentStack.Spacing, Tag = "AiRuntimeBodyHost" };
        bodyHost.Children.Add(new TextBlock
        {
            Text = "Načítám stav AI runtime…",
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        });
        ContentStack.Children.Add(bodyHost);

        SafeTaskService.Forget(
            LoadAiRuntimeBodyDeferredAsync(bodyHost, _navigationGeneration, token),
            "ai-runtime",
            "Deferred runtime status");
        return Task.CompletedTask;
    }
}
