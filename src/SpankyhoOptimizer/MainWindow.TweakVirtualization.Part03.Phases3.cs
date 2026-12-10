using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private UIElement BuildVirtualSectionDashboardPhase(string section)
    {
        int total = _tweaks.Count;
        int recommended = 0;
        int loaded = 0;
        int active = 0;
        var groupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in _tweaks)
        {
            if (tweak.Recommended) recommended++;
            if (tweak.IsLoaded)
            {
                loaded++;
                if (tweak.Current) active++;
            }
            groupNames.Add(tweak.Group);
        }
        int groups = groupNames.Count;

        return BuildVirtualSectionDashboardBuildPhase(section, total, recommended, loaded, active, groups);
    }
}
