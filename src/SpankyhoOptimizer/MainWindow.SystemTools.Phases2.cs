using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadActivityProcessesAsyncPhase(StackPanel host, CancellationToken token, int generation)
    {
        try
        {
            var rows = await ActivityProcessSnapshotService.GetAsync(token).ConfigureAwait(false);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "activity") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "activity" ||
                    !ReferenceEquals(_activityProcessRowsHost, host) ||
                    _activityProcessSurface == null ||
                    !ContentStack.Children.Contains(_activityProcessSurface))
                    return;
                host.Children.Clear();
                foreach (var row in rows) host.Children.Add(new TextBlock { Text = $"{row.Name}  •  PID {row.Id}  •  {row.Mb} MB", FontSize = 12 });
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("activity", "Process inventory failed", ex);
            if (generation == _navigationGeneration && _section == "activity")
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (ReferenceEquals(_activityProcessRowsHost, host))
                    {
                        host.Children.Clear();
                        host.Children.Add(new TextBlock
                        {
                            Text = "Seznam procesů není dostupný.",
                            Foreground = TextSecondaryBrush(), FontSize = 12
                        });
                    }
                });
        }
    }
}
