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

    private void AttachCachedElementPhase(UIElement element, bool deferHostInvalidation)
    {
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
}
