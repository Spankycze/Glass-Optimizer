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

    private Task RefreshBackgroundActivityFromUiAsyncPhase(StackPanel host, IReadOnlyList<StartupEntry> startup, CancellationToken token, int generation)
    {
        host.Children.Clear();
        host.Children.Add(new TextBlock
        {
            Text = "Aktualizuji procesy…",
            Foreground = TextSecondaryBrush()
        });
        return RefreshAndFinishAsync();

        async Task RefreshAndFinishAsync()
        {
            try
            {
                await LoadBackgroundActivityPanelAsync(host, startup, generation,
                    token, _backgroundActivityRunningOnly);
            }
            finally
            {
                FinishBackgroundActivityScan(host, generation);
            }
        }
    }
}
