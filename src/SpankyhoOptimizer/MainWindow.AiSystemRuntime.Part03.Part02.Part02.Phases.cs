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

    private Border BuildRuntimeToggleRowPhase(string title, Func<bool, Task> onChanged, Grid grid, ToggleSwitch toggle, bool suppressToggle, bool busy, bool lastAccepted)
    {
        toggle.Toggled += (_, _) =>
        {
            if (suppressToggle) return;
            if (busy)
            {
                suppressToggle = true;
                try { toggle.IsOn = lastAccepted; }
                finally { suppressToggle = false; }
                return;
            }

            bool requested = toggle.IsOn;
            SafeTaskService.Forget(ApplyAsync(), "ai-runtime", "Verified runtime toggle " + title);

            async Task ApplyAsync()
            {
                busy = true;
                toggle.IsEnabled = false;
                try
                {
                    await onChanged(requested);
                    lastAccepted = requested;
                    LogService.Info("ai-runtime", $"RUNTIME_TOGGLE_OK title={title} requested={requested}");
                }
                catch (Exception ex)
                {
                    suppressToggle = true;
                    try { toggle.IsOn = lastAccepted; }
                    finally { suppressToggle = false; }
                    LogService.Error("ai-runtime", $"RUNTIME_TOGGLE_FAIL title={title} requested={requested}", ex);
                    try
                    {
                        await ShowMessageAsync(title, ex.Message);
                    }
                    finally
                    {
                        // The write may have succeeded before a restore/agent failure.
                        // Reload persisted state even if the error dialog itself fails.
                        if (_section == "ai-runtime")
                            await RefreshAiRuntimePageAsync();
                    }
                }
                finally
                {
                    toggle.IsEnabled = true;
                    busy = false;
                }
            }
        };
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return new Border
        {
            Background = null,
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(4, 7, 4, 7),
            Child = grid
        };
    }
}
