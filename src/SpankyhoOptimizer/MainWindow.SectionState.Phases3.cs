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

    private void AttachCachedElementPhase2(UIElement element, bool deferHostInvalidation, DependencyObject? currentParent)
    {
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

        AttachCachedElementPhase(element, deferHostInvalidation);
    }
}
