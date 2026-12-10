using System;
using System.Collections.Generic;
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

    private async Task LoadAppHealthAsyncPhase(StackPanel body, CancellationToken token, int generation)
    {
        try
        {
            var checks = await AdvancedCenterService.GetAppHealthAsync(token);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "fixer" || !ReferenceEquals(_fixerAppHealthHost, body)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "fixer" || !ReferenceEquals(_fixerAppHealthHost, body)) return;
                body.Children.Clear();
                foreach (var c in checks)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    row.Children.Add(Badge(c.Ok ? "OK" : "PROBLÉM", c.Ok ? "SpankySuccessBrush" : "SpankyWarningBrush"));
                    row.Children.Add(new TextBlock { Text = c.Name + " — " + c.Detail, Foreground = c.Ok ? TextPrimaryBrush() : UiBrush("SpankyWarningBrush"), TextWrapping = TextWrapping.Wrap });
                    body.Children.Add(row);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("fixer", "App Health failed", ex);
            if (!token.IsCancellationRequested)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration ||
                        _section != "fixer" || !ReferenceEquals(_fixerAppHealthHost, body)) return;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Stav aplikace se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadAppHealthAsync(body, token)));
                });
            }
        }
    }
}
