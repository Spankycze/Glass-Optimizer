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

    private async Task<bool> BuildSectionDispatchPhase1AsyncPhase(string key, CancellationToken token)
    {
        if (key == "restore")
        {
            await BuildRestorePageAsync(token);
            return true;
        }
        if (key == "logs")
        {
            BuildLogsPageAsync(token);
            return true;
        }
        if (key == "extensions")
        {
            await BuildExtensionsPageAsync(token);
            return true;
        }
        if (key == "spicetify")
        {
            await BuildSpicetifyPageAsync(token);
            return true;
        }
        if (key == "themes")
        {
            if (!TryAttachThemesPageCache())
            {
                BuildThemesPage();
                CaptureThemesPageCache();
            }
            return true;
        }
        return false;
    }
}
