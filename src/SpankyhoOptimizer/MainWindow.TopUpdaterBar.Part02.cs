using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void EnsureTopUpdaterPillAttached()
    {
        if (AppTitleBar == null || AppTitleBar.ColumnDefinitions.Count < 2)
            return;

        if (_topUpdaterPill != null && ReferenceEquals(_topUpdaterPill.Parent, AppTitleBar))
        {
            _topUpdaterPill.Height = UseGlassChrome ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact;
            return;
        }

        var (glassHighlight, contentGrid) = BuildTopUpdaterPillContent();
        AttachTopUpdaterPill(glassHighlight, contentGrid);
    }

    private void ApplyTopUpdaterAvailableVisual(AppUpdateManifest manifest)
    {
        if (_topUpdaterPill == null || _topUpdaterStatusText == null || _topUpdaterTrack == null || _topUpdaterRightText == null)
            return;

        string publicVersion = RuntimeVersionInfo.PublicVersion(manifest.Version);
        _topUpdaterStatusText.Text = $"Aktualizace {publicVersion}";
        _topUpdaterTrack.Visibility = Visibility.Collapsed;
        _topUpdaterRightText.Visibility = Visibility.Visible;
        _topUpdaterRightText.Text = "Instalovat";
        _topUpdaterRightText.MinWidth = 0;

        string tip = $"Dostupná nová verze Glass Optimizer {publicVersion}.\nKliknutím spustíš stažení a tichou instalaci.";
        if (!string.IsNullOrWhiteSpace(manifest.Changelog))
        {
            string firstLine = manifest.Changelog.Trim().Split('\n')[0].Trim();
            if (firstLine.Length > 120) firstLine = firstLine[..120] + "…";
            tip += "\n" + firstLine;
        }
        ToolTipService.SetToolTip(_topUpdaterPill, tip);
    }


}
