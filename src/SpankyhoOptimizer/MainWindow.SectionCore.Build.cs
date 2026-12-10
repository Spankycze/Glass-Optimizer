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

    private void BuildSubSelector(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        long subSelectorStartMs = navPhase.ElapsedMilliseconds;
        if (_subOptions.TryGetValue(key, out string[] value))
        {
            if (_sub == null)
            {
                _sub = value[0];
            }
            if (Array.IndexOf(value, _sub) < 0)
            {
                _sub = value[0];
            }
            bool deferComponentsServiceSelector =
                key == "components" && string.Equals(_sub, "Služby", StringComparison.Ordinal);
            if (!deferComponentsServiceSelector)
            {
                BuildSubSelector(key, value);
            }
            else
            {
                int selectorGeneration = generation;
                string[] selectorOptions = value;
                SafeTaskService.Forget(
                    CompleteDeferredComponentsSelectorAsync(selectorOptions, selectorGeneration, token),
                    "components",
                    "Deferred Components selector");
            }
        }
        else
        {
            _sub = null;
        }
        long subSelectorMs = navPhase.ElapsedMilliseconds - subSelectorStartMs;
        if (subSelectorMs >= 5)
            LogService.Info("performance", $"NAV_SUBSELECTOR_PHASE section={key} sub={_sub ?? "-"} ms={subSelectorMs}");
    }

    private async Task<bool> BuildSectionPageAsync(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (await BuildSectionPageCoreAsync(key, token, generation, navPhase)) return true;
        return await BuildSectionPageTailAsync(key, token, generation, navPhase);
    }
}

