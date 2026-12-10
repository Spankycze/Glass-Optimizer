using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunCommunityCursorLayoutTryPhaseAsync(AppWindow appWindow, string output)
    {
        await ChangeThemeAsync(AppThemePreference.Dark);
        _sub = null;
        await ShowSectionAsync("cursor");
        foreach (var size in new[] { new SizeInt32(980, 680), new SizeInt32(1320, 860) })
        {
            await RunCommunityCursorLayoutSizePhaseAsync(appWindow, output, size);
        }
    }
}

