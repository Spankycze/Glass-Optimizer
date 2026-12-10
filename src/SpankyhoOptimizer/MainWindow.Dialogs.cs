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
    private async Task ShowMessageAsync(string title, string text)
    {
        await ShowStyledInfoAsync(title, text, "Zavřít");
    }

    private Button QuickButton(string text, Func<Task> action, Func<bool>? canExecute = null)
    {
        Button b = new Button { Content = text };
        ApplyPillButtonAppearance(b);
        b.MinHeight = UseGlassChrome ? 36 : 35;
        b.CornerRadius = new CornerRadius(UseGlassChrome ? 14 : 7);
        b.Padding = new Thickness(UseGlassChrome ? 15 : 13, 6, UseGlassChrome ? 15 : 13, 6);
        b.FontSize = 12.5;
        if (!UseNeutralSectionChrome) AttachHoverMotion(b, 1.012f);
        int actionBusy = 0;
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

    private void BuildMemoryActions()
    {
        BuildMemoryState();
        var defaults = new StackPanel { Spacing = 8 };
        defaults.Children.Add(new TextBlock { Text = "Plánování aktivních aplikací — výchozí nastavení Windows", Foreground = TextPrimaryBrush(), FontWeight = FontWeights.SemiBold });
        defaults.Children.Add(new TextBlock { Text = "Systémová cache — výchozí nastavení Windows", Foreground = TextPrimaryBrush(), FontWeight = FontWeights.SemiBold });
        defaults.Children.Add(new TextBlock { Text = "Stránkovací soubor — spravuje Windows", Foreground = TextPrimaryBrush(), FontWeight = FontWeights.SemiBold });
        defaults.Children.Add(new TextBlock { Text = "Doporučené nastavení ponechává plánování, systémovou cache a stránkovací soubor na bezpečných výchozích hodnotách Windows.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        ContentStack.Children.Add(VisualPanel("\uE950", "Paměť a plánování", "Doporučené = bezpečné výchozí hodnoty Windows", defaults));
        var memoryTools = new StackPanel { Spacing = 8 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8.0 };
        row.Children.Add(QuickButton("Spustit údržbu paměti", async delegate
        {
            await WindowsActions.RunIdleMaintenanceAsync();
        }));
        row.Children.Add(QuickButton("Komprese paměti", async delegate
        {
            var state = await WindowsActions.GetMemoryCompressionAsync();
            var result = await ShowStyledChoiceAsync("Komprese paměti", state + "\n\nVe Windows je doporučené ponechat ji zapnutou.", "Zapnout", "Vypnout");
            if (result == 0) return;
            bool enable = result == 1;
            await WindowsActions.SetMemoryCompressionAsync(enable);
            InvalidateMemoryRecommendedPanel();
            var readback = await WindowsActions.GetMemoryCompressionAsync();
            bool verified = readback.Contains(enable.ToString(), StringComparison.OrdinalIgnoreCase);
            ShowActionFeedback("Komprese paměti", verified ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed, readback);
            if (_section == "memory") await ShowSectionAsync("memory");
        }));
        memoryTools.Children.Add(row);
        memoryTools.Children.Add(BuildGTweakMemoryAdvancedActions());
        ContentStack.Children.Add(BuildDashboardExpander(
            "Paměťové nástroje",
            "Údržba paměti • komprese • pokročilé čištění",
            memoryTools));
    }

    private Border? _storageToolsCard;
    private StackPanel? _storageActionsHost;
    private StackPanel? _storageActionsQueuedHost;
    private int _storageActionsQueuedGeneration;

    private Border EnsureStorageActionsCard()
    {
        if (_storageToolsCard != null)
            return _storageToolsCard;

        var root = new StackPanel { Spacing = 8 };
        _storageToolsCard = BuildDashboardExpander(
            "Storage nástroje",
            "Optimize Drives • NTFS • Windows.old • cache",
            root);

        if (_storageToolsCard.Child is Expander expander)
        {
            bool materialized = false;
            expander.Expanding += (_, _) =>
            {
                if (materialized) return;
                materialized = true;

                var main = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                main.Children.Add(QuickButton("Otevřít Optimize Drives", delegate
                {
                    ProcessRunner.Open("dfrgui.exe");
                    return Task.CompletedTask;
                }));
                root.Children.Add(main);
                root.Children.Add(BuildGTweakStorageActions());
            };
        }

        return _storageToolsCard;
    }

    private void BuildStorageActions(CancellationToken token)
    {
        _storageActionsHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        ContentStack.Children.Add(_storageActionsHost);
        ScheduleStorageActions(_storageActionsHost, token);
    }

    private void ScheduleStorageActions(StackPanel host, CancellationToken token)
    {
        int generation = _navigationGeneration;
        if (host.Children.Count > 0 ||
            (ReferenceEquals(_storageActionsQueuedHost, host) &&
             _storageActionsQueuedGeneration == generation)) return;
        _storageActionsQueuedHost = host;
        _storageActionsQueuedGeneration = generation;

        void ReleaseQueueTicket()
        {
            if (ReferenceEquals(_storageActionsQueuedHost, host) &&
                _storageActionsQueuedGeneration == generation)
            {
                _storageActionsQueuedHost = null;
                _storageActionsQueuedGeneration = 0;
            }
        }

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ReleaseQueueTicket();
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !ReferenceEquals(_storageActionsHost, host) ||
                host.Children.Count > 0) return;

            var sw = Stopwatch.StartNew();
            AddElementToSubHost(host, EnsureStorageActionsCard());
            SchedulePageScrollPolicyRefresh();
        }))
            ReleaseQueueTicket();
    }

    private Border? _gpuToolsCard;
    private bool _gpuToolsQueued;


}
