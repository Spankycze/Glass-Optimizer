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

    private bool TryAddToPanelPhase(Panel host, UIElement element)
    {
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
}
