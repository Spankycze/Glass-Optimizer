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
    private async Task LoadAiRuntimeActionsDeferredAsync(
        Grid host,
        int generation,
        CancellationToken token)
    {
        try
        {
        var loaded = await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return (
                Actions: BuildAiActionsSnapshot(
                    AiSystemResourceManagerService.ReadItems(),
                    AiSystemResourceManagerService.ReadActionHistory()),
                Feedback: AiThirdPartyIdleAutomationService.ReadFeedbackForUi());
        }, token);
        var snapshot = loaded.Actions;

        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "ai-runtime")
            return;

        var actions = BuildAiRuntimeActionsShell(host, snapshot);
        if (await BuildAiRuntimeActionItemsAsync(actions, snapshot, generation, token)) return;
        BuildAiRuntimeActionsTail(actions, snapshot, loaded.Feedback, generation, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("ai-runtime", "AI Actions snapshot or render failed", ex);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration || _section != "ai-runtime")
                return;
            host.Children.Clear();
            var error = new StackPanel { Spacing = 8 };
            error.Children.Add(new TextBlock
            {
                Text = "Akce AI se nepodařilo načíst. Ostatní AI Runtime zůstává funkční.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = WarningBrush()
            });
            error.Children.Add(QuickButton("Zkusit znovu", () =>
                LoadAiRuntimeActionsDeferredAsync(host, generation, token)));
            host.Children.Add(error);
        }
    }


}
