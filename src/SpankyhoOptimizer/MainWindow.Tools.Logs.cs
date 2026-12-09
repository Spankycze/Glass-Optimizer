using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildLogsPageAsync(CancellationToken token)
    {
        int generation = _navigationGeneration;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Obnovit", BuildLogsPageRefreshAsync));
        actions.Children.Add(QuickButton("Otevřít složku", () => { Directory.CreateDirectory(LogService.Root); ProcessRunner.Open(LogService.Root); return Task.CompletedTask; }));
        ContentStack.Children.Add(BuildSectionHero("logs", "Diagnostics", "Monitor / Log", "Rychlý přehled posledních událostí Optimizeru bez skrytých filtrů.", actions));

        var host = new StackPanel { Spacing = 8 };
        host.Children.Add(new TextBlock { Text = "Načítám log…", Foreground = TextSecondaryBrush() });
        ContentStack.Children.Add(BuildSectionSurface("logs", "Live log", "Zobrazeno maximálně posledních 2500 řádků", host));

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "logs") return;
            var box = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                MinHeight = 500,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono"),
                FontSize = 11.5,
                Text = "Načítám log…"
            };
            host.Children.Clear();
            host.Children.Add(box);
            SafeTaskService.Forget(LoadLogTailAsync(box, token, generation), "logs", "Load log tail");
        });
    }

    private async Task LoadLogTailAsync(TextBox box, CancellationToken token, int generation)
    {
        var allLines = await LogTailService.ReadTailLinesAsync(LogService.PathName, maxLines: 2500, token: token).ConfigureAwait(false);
        if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "logs") return;
        if (allLines.Length == 0) allLines = new[] { "Log je zatím prázdný." };
        int start = Math.Max(0, allLines.Length - 2500);
        var sb = new StringBuilder(Math.Min(512 * 1024, Math.Max(256, (allLines.Length - start) * 96)));
        for (int i = start; i < allLines.Length; i++)
        {
            if (sb.Length != 0) sb.AppendLine();
            sb.Append(allLines[i]);
        }
        string text = sb.ToString();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () =>
            {
                if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "logs")
                    box.Text = text;
            });
    }

    private Task BuildLogsPageRefreshAsync() => ShowSectionAsync("logs");
}
