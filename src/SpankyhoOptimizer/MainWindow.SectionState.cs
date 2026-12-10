using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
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
    private void ThrowIfNavigationStale(int generation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration)
            throw new OperationCanceledException(token);
    }

    private void AttachCachedElement(UIElement element, bool deferHostInvalidation = false)
    {
        DependencyObject? currentParent = VisualTreeHelper.GetParent(element);
        // A cached child added during the current navigation pass can already belong to
        // ContentStack while the visual tree has not measured it yet. VisualTreeHelper then
        // reports no parent and a second Add fails inside the WinUI projection (0x800F1000).
        if (ReferenceEquals(currentParent, ContentStack) || ContentStack.Children.Contains(element))
            return;

        if (currentParent is Panel parent)
        {
            // A direct parent already owns the child; avoid scanning detached hosts.
            parent.Children.Remove(element);
        }
        else
        {
            // An unrealized host reports no visual parent, so the attach index names its owner.
            if (_cachedElementAttachHosts.TryGetValue(element, out var detachedHost) &&
                detachedHost.Children.Contains(element))
            {
                detachedHost.Children.Remove(element);
                _cachedElementAttachHosts.Remove(element);
            }
            else if (element is FrameworkElement frameworkElement &&
                     frameworkElement.Parent is Panel logicalParent &&
                     !ReferenceEquals(logicalParent, ContentStack))
            {
                // A host dropped without cleanup keeps logical ownership of the cached child
                // even after VisualTreeHelper reports no parent. Adding it again fails inside
                // the WinUI list projection as 0x800F1000, so release that invisible owner.
                logicalParent.Children.Remove(element);
            }
            else
            {
                // Fallback for legacy/unindexed hosts.
                foreach (var legacyHost in _detachedNavigationHosts)
                {
                    if (!legacyHost.Children.Contains(element))
                        continue;

                    legacyHost.Children.Remove(element);
                    break;
                }
            }
        }

        if (!TryAddToPanel(ContentStack, element))
            return;

        // Cached WinUI elements can retain their previous measure slot after they are detached
        // from a taller page. Force a fresh measure so a short page (notably Overview) cannot
        // inherit the previous section's height and falsely enable scrolling.
        element.InvalidateMeasure();
        element.InvalidateArrange();
        if (!deferHostInvalidation)
        {
            ContentStack.InvalidateMeasure();
            ContentStack.InvalidateArrange();
            _contentLayerHost?.InvalidateMeasure();
            PageHost?.InvalidateMeasure();
        }
    }

    // WinUI refuses a reattach whose owner it still counts, and a rejected Add that leaves a
    // DispatcherQueue callback is stowed by CoreMessaging (0xC000027B) and kills the process
    // without reaching any application crash handler. Every cached-element reattach therefore
    // releases the known owners first and swallows the residual refusal as a logged miss.
    private bool TryAddToPanel(Panel host, UIElement element)
    {
        if (host.Children.Contains(element))
            return true;

        if (_cachedElementAttachHosts.TryGetValue(element, out var lastHost) &&
            !ReferenceEquals(lastHost, host) && lastHost.Children.Contains(element))
        {
            lastHost.Children.Remove(element);
            _cachedElementAttachHosts.Remove(element);
        }
        else if (VisualTreeHelper.GetParent(element) is Panel visualParent && !ReferenceEquals(visualParent, host))
        {
            visualParent.Children.Remove(element);
        }
        else if (element is FrameworkElement frameworkElement &&
                 frameworkElement.Parent is Panel logicalParent &&
                 !ReferenceEquals(logicalParent, host))
        {
            logicalParent.Children.Remove(element);
        }
        else
        {
            foreach (var legacyHost in _detachedNavigationHosts)
            {
                if (!legacyHost.Children.Contains(element))
                    continue;

                legacyHost.Children.Remove(element);
                break;
            }
        }

        try
        {
            host.Children.Add(element);
            // A host dropped without cleanup would otherwise keep its last child indexed forever.
            if (_cachedElementAttachHosts.Count > 512)
                _cachedElementAttachHosts.Clear();
            _cachedElementAttachHosts[element] = host;
            return true;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            _cachedElementAttachHosts.Remove(element);
            // Every known owner was already released above, so the reported parents are the
            // residual holder that WinUI still counts and this helper cannot detach.
            var residualHolder = "-";
            foreach (var legacyHost in _detachedNavigationHosts)
            {
                if (!legacyHost.Children.Contains(element)) continue;
                residualHolder = legacyHost.GetType().Name;
                break;
            }

            LogService.Error("navigation",
                "SUBHOST_ADD_REJECTED hr=0x" + ex.HResult.ToString("X8") +
                " host=" + host.GetType().Name +
                " element=" + element.GetType().Name +
                " visualParent=" + (VisualTreeHelper.GetParent(element)?.GetType().Name ?? "-") +
                " logicalParent=" + (element is FrameworkElement fe ? fe.Parent?.GetType().Name ?? "-" : "-") +
                " queuedHolder=" + residualHolder,
                ex);
            return false;
        }
    }

    private void AddElementToSubHost(StackPanel host, UIElement element)
    {
        // A refused storage card must not stay half-attached: drop the whole cached page so the
        // next visit rebuilds it from scratch.
        if (!TryAddToPanel(host, element))
            InvalidateStoragePageCache(true);
    }

    private void QueueDetachedNavigationHostCleanup(StackPanel host)
    {
        if (host.Children.Count == 0)
            return;

        // Hide old, non-interactive content immediately so a hidden heavy page
        // cannot participate in layout/composition while low-priority cleanup
        // incrementally removes its children. Cached roots still reparent safely.
        if (host.Visibility != Visibility.Collapsed)
            host.Visibility = Visibility.Collapsed;
        host.IsHitTestVisible = false;
        // Keep detach O(1): cached elements can reattach through the existing queue fallback.
        // Eagerly indexing every child here made large Startup pages charge their teardown cost
        // to the next section's foreground navigation.
        _detachedNavigationHosts.Enqueue(host);
        ScheduleDetachedNavigationHostCleanup(delayFirstFrame: true);
    }

    // Do not let a continuous stream of navigation events starve native
    // WinUI wrapper cleanup indefinitely. Always keep teardown on the
    // low-priority dispatcher; only bound the initial debounce.
    internal static bool ShouldBeginDetachedHostCleanup(TimeSpan idle, TimeSpan queuedFor, int pendingHosts)
        => idle >= TimeSpan.FromMilliseconds(140)
            || queuedFor >= TimeSpan.FromMilliseconds(420)
            || (pendingHosts >= 4 && queuedFor >= TimeSpan.FromMilliseconds(120));


    // Overview is the first visible section. Reading the full tweak catalog
    // merely to obtain its immutable label/icon can initialize unrelated
    // source indexes on the WinUI dispatcher. Keep the Overview metadata
    // locally until another section actually needs CatalogService.
    private static readonly SectionDefinition StartupOverviewSection = new(
        "overview", "Přehled", "Stav systému a rychlé profily", "\uE80F");
    // System's immutable metadata is needed before its tweak catalog. Using
    // this value-equal record avoids making the UI wait for CatalogService's
    // first static initialization during the navigation shell phase.
    private static readonly SectionDefinition StartupSystemSection = new(
        "system", "Systémové tweaky", "Windows, boot a virtualizace", "\uE770");
}
