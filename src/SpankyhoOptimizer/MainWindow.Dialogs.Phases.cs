using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{

    private Button QuickButtonPhase(string text, Func<Task> action, Func<bool>? canExecute, Button b, int actionBusy)
    {
        b.Click += async delegate
        {
            try
            {
                if (Interlocked.Exchange(ref actionBusy, 1) != 0)
                {
                    LogService.Info("ui", $"QUICK_ACTION_DUPLICATE_BLOCKED text={text}");
                    return;
                }

                object normalContent = b.Content;
                // Keep focus while guarded async work runs; actionBusy blocks duplicate activation.
                b.Content = "Pracuji\u2026";
                try
                {
                    await action();
                }
                catch (Exception ex)
                {
                    LogService.Error($"Quick action failed: {text} | HRESULT=0x{ex.HResult:X8}", ex);
                    ShowActionFeedback(text, ActionFeedbackKind.Failed, ex.Message);
                    await ShowMessageAsync("Chyba", ex.Message);
                }
                finally
                {
                    b.Content = normalContent;
                    b.IsEnabled = canExecute?.Invoke() ?? true;
                    Interlocked.Exchange(ref actionBusy, 0);
                }
            }
            catch (Exception ex)
            {
                // An asynchronous event handler must never let an exception reach
                // the WinUI dispatcher; a failed feedback dialog would otherwise crash.
                Interlocked.Exchange(ref actionBusy, 0);
                LogService.Error($"Quick action handler failed: {text} | HRESULT=0x{ex.HResult:X8}", ex);
            }
        };
        return b;
    }
}
