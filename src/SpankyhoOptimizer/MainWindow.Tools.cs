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

    private Task BuildFixerPageAsync(CancellationToken token)
    {
        if (TryAttachFixerPageCache(token)) return Task.CompletedTask;
        var fixedUi = GetFixerStaticElements();
        ContentStack.Children.Add(fixedUi[0]);
        // Builders only construct UI and return completed tasks.
        _ = BuildAppHealthAsync(token);
        for (int i = 1; i < fixedUi.Count; i++) ContentStack.Children.Add(fixedUi[i]);
        CaptureFixerPageCache();
        ScheduleDeferredFixerHero(token);
        ScheduleDeferredFixerStaticActions(token);
        // The builder creates a placeholder; start its loader on first navigation.
        if (_fixerAppHealthHost is { } healthHost)
            SafeTaskService.Forget(LoadAppHealthAsync(healthHost, token), "fixer", "Initial App Health");
        return Task.CompletedTask;
    }
}
