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

    private async Task<bool> BuildSectionPageCoreAsync(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (await BuildSectionDispatchPhase1Async(key, token, generation, navPhase)) return true;
        if (await BuildSectionDispatchPhase2Async(key, token, generation, navPhase)) return true;
        return await BuildSectionDispatchPhase3Async(key, token, generation, navPhase);
    }
}

