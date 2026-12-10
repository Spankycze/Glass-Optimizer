using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Button StyledDialogButtonPhase(string text, Func<Task> action, Button b)
    {
        int actionBusy = 0;
        b.Click += (_, _) =>
        {
            if (Interlocked.Exchange(ref actionBusy, 1) != 0)
            {
                LogService.Info("dialog", $"DIALOG_ACTION_DUPLICATE_BLOCKED text={text}");
                return;
            }

            SafeTaskService.Forget(RunDialogActionOnceAsync(), "dialog", "Dialog button action");
        };

        async Task RunDialogActionOnceAsync()
        {
            object normalContent = b.Content;
            // Preserve keyboard focus while the single-flight guard blocks duplicate activation.
            b.Content = "Pracuji\u2026";
            try
            {
                await action();
            }
            finally
            {
                b.Content = normalContent;
                b.IsEnabled = true;
                Interlocked.Exchange(ref actionBusy, 0);
            }
        }

        return b;
    }
}
