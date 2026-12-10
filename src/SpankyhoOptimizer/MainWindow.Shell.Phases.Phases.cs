using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildShellChromePhasePhase(System.Diagnostics.Stopwatch shellPhase, long rootCreateMs, long rootColumnsMs, long rootLayoutMs, long heroMs, long tabsMs, long subNavMs, long hostMs, long actionMs)
    {
        AdminBadge = new TextBlock { Text = "Správce", Visibility = Visibility.Collapsed };
        long titleStartMs = shellPhase.ElapsedMilliseconds;
        AppTitleBar = new Grid
        {
            Height = _darkTheme ? ShellTitleBarHeight : 36,
            Padding = new Thickness(_darkTheme ? 20 : 12, 0, 142, 0),
            Visibility = Visibility.Collapsed
        };
        long titleBuildMs = shellPhase.ElapsedMilliseconds;
        Grid.SetColumnSpan(AppTitleBar, 2);
        Grid.SetRow(AppTitleBar, 0);
        AppTitleBar.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetZIndex(AppTitleBar, 200);
        RootGrid.Children.Add(AppTitleBar);
        long titleAttachMs = shellPhase.ElapsedMilliseconds;
        InitializeRoundedGlassWindow();
        Content = RootGrid;
        long titleSetMs = shellPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"TITLEBAR_BUILD_PHASE buildMs={titleBuildMs-titleStartMs} attachMs={titleAttachMs-titleBuildMs} setMs={titleSetMs-titleAttachMs} syncActivation=true");
        long totalMs = shellPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"SHELL_PHASE rootCreateMs={rootCreateMs} columnsMs={rootColumnsMs - rootCreateMs} rowsMs={rootLayoutMs - rootColumnsMs} rootLayoutMs={rootLayoutMs - rootCreateMs} placeholderMs={heroMs - rootLayoutMs} heroMs={heroMs} tabsMs={tabsMs - heroMs} subNavMs={subNavMs - tabsMs} hostMs={hostMs - subNavMs} actionMs={actionMs - hostMs} tailMs={totalMs - actionMs} totalMs={totalMs}");
    }
}
