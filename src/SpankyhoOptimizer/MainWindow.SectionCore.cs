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
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{
    private async Task ShowSectionCoreAsync(string key, int generation, CancellationToken token)
    {
        var (shellHandled, navPhase) = ShowSectionShellPhase(key, generation, token);
        if (shellHandled) return;
        var (catalogHandled, tweakCacheKey, systemForeground, systemCatalogMs, deferSystemCatalog) = await ShowSectionCatalogPhaseAsync(key, token, generation, navPhase);
        if (catalogHandled) return;
        await ShowSectionRenderPhaseAsync(key, token, generation, navPhase, tweakCacheKey, systemForeground, systemCatalogMs, deferSystemCatalog);
    }
}
