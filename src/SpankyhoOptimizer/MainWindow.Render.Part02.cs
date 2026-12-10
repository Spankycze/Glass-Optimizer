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
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void RenderSectionError(string key, string id, Exception ex, int generation)
    {
        RenderSectionErrorPhase(key, id, ex, generation);
    }

    public async Task RunSectionSmokeTestAsync()
    {
        foreach (string key in CatalogService.Sections.Select(x => x.Key))
        {
            if (key == "components")
            {
                LogService.Info("section-smoke", "SKIP components (replaced by ai-runtime)");
                continue;
            }
            LogService.Info("section-smoke", "ENTER " + key); await ShowSectionAsync(key); await AssertSectionLayoutHealthyAsync(key); EnsureNavigationHealthy(key); LogService.Info("section-smoke", "OK " + key); await Task.Delay(15);
        }
        var wmRead = Stopwatch.StartNew();
        WindowsModernizerSnapshot wm = WindowsModernizerService.ReadSnapshot();
        wmRead.Stop();
        await RunSectionSmokeTestAsyncPhase(wmRead, wm);
    }

    private static List<UIElement> SnapshotChildren(StackPanel source)
    {
        int count = source.Children.Count;
        var snapshot = new List<UIElement>(count);
        for (int i = 0; i < count; i++)
            snapshot.Add(source.Children[i]);
        return snapshot;
    }

    private async Task CompleteDeferredServiceChromeAsync(int generation, CancellationToken token)
    {
        await Task.Delay(180, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "components" || _sub != "Služby")
            return;

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "components" || _sub != "Služby") return;
            BuildComponentsContextActions();
            BuildWindowsModernizerVendorPanel(token);
            CaptureComponentsPageCache("Služby");
        });
    }

    private async Task CompleteDeferredComponentsSelectorAsync(string[] options, int generation, CancellationToken token)
    {
        await Task.Delay(60, token).ConfigureAwait(false);
        if (token.IsCancellationRequested || generation != _navigationGeneration) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "components" || _sub != "Služby") return;
            BuildSubSelector("components", options);
        });
    }

    private void BuildSubSelector(string section, string[] options)
    {
        BuildSubSelectorPhase(section, options);
    }

    private void BuildTweakCards()
    {
        if (UseVirtualTweakRows())
        {
            BuildVirtualTweakCards();
            return;
        }
        ClearVirtualTweakRows();
        BuildClassicTweakCards(ContentStack);
    }

    private void BuildClassicTweakCards(Panel host)
    {
        var groups = new Dictionary<string, List<TweakDefinition>>();
        var order = new List<string>();
        foreach (TweakDefinition tweak in _tweaks)
        {
            if (!groups.TryGetValue(tweak.Group, out List<TweakDefinition>? items))
            {
                items = new List<TweakDefinition>();
                groups[tweak.Group] = items;
                order.Add(tweak.Group);
            }
            items.Add(tweak);
        }

        foreach (string groupName in order)
        {
            List<TweakDefinition> items = groups[groupName];
            host.Children.Add(CreateClassicTweakGroupHeader(groupName, items.Count));
            foreach (TweakDefinition tweak in items)
                host.Children.Add(CreateClassicTweakCard(tweak));
        }
    }

    private Border CreateClassicTweakGroupHeader(string groupName, int count)
    {
        return CreateClassicTweakGroupHeaderPhase(groupName, count);
    }

    private Border CreateClassicTweakCard(TweakDefinition tweak)
    {
        tweak.PropertyChanged -= Tweak_PropertyChanged;
        tweak.PropertyChanged += Tweak_PropertyChanged;
        return CreateTweakCard(tweak);
    }

    // Headings may also be grid-backed after the UI rework. Count only
    // actual tweak models, never arbitrary visual shapes or header containers.
    private static int CountClassicTweakCards(Panel? host) =>
        host?.Children.OfType<Border>().Count(x => x.Tag is TweakDefinition) ?? 0;

    private void Tweak_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Pending" or "Current" or "IsLoaded") QueueDirtyStateRefresh();
    }

    private void QueueDirtyStateRefresh()
    {
        if (Interlocked.Exchange(ref _dirtyRefreshQueued, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref _dirtyRefreshQueued, 0);
            UpdateDirtyState();
        }))
            Interlocked.Exchange(ref _dirtyRefreshQueued, 0);
    }
}
