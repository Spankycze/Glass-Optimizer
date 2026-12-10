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
    private const double TopUpdaterPillWidth = 264d;
    private const double TopUpdaterPillHeightGlass = 30d;
    private const double TopUpdaterPillHeightCompact = 28d;

    private static readonly Windows.UI.Color TopUpdaterTextColor = Windows.UI.Color.FromArgb(255, 234, 252, 241);
    private static readonly Windows.UI.Color TopUpdaterAccentTextColor = Windows.UI.Color.FromArgb(255, 111, 240, 162);
    private static readonly Windows.UI.Color TopUpdaterBorderColor = Windows.UI.Color.FromArgb(148, 91, 226, 138);
    private static readonly Windows.UI.Color TopUpdaterTrackColor = Windows.UI.Color.FromArgb(150, 7, 19, 14);
    private static readonly Windows.UI.Color TopUpdaterTrackBorderColor = Windows.UI.Color.FromArgb(72, 111, 240, 162);
    private static readonly Windows.UI.Color TopUpdaterFillStartColor = Windows.UI.Color.FromArgb(255, 52, 211, 122);
    private static readonly Windows.UI.Color TopUpdaterFillEndColor = Windows.UI.Color.FromArgb(255, 110, 244, 166);

    private AppUpdateManifest? _availableAppUpdateManifest;
    private Border? _topUpdaterPill;
    private Border? _topUpdaterHoverLayer;
    private TextBlock? _topUpdaterStatusText;
    private Border? _topUpdaterTrack;
    private Border? _topUpdaterFill;
    private TextBlock? _topUpdaterRightText;
    private WriteableBitmap? _topUpdaterMatrixBitmap;
    private DispatcherTimer? _topUpdaterScrambleTimer;
    private Storyboard? _topUpdaterFillStoryboard;
    private int _topUpdaterProgressPercent;
    private bool _topUpdaterBusy;
    private bool _topUpdaterRestarting;
    private int _topUpdaterScrambleStep;

    private static WriteableBitmap BuildTopUpdaterMatrixBitmap()
    {
        // 2x HiDPI tmavý skleněný dot-matrix pro sladění s Dark Glass UI:
        // hluboký smaragdový základ + jemná 3x3 DIP pixelová mřížka.
        const int width = 528;
        const int height = 60;
        var bitmap = new WriteableBitmap(width, height);
        byte[] pixels = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            bool yGap = (y % 6) >= 4;
            int rowOffset = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                bool isGap = yGap || (x % 6) >= 4;
                int offset = rowOffset + (x * 4);
                if (isGap)
                {
                    // Jemná smaragdová mřížka (#1A4D36, premultiplied A=228)
                    pixels[offset] = 48;
                    pixels[offset + 1] = 69;
                    pixels[offset + 2] = 23;
                    pixels[offset + 3] = 228;
                }
                else
                {
                    // Hluboká tmavá skleněná buňka (#0E2C20, premultiplied A=228)
                    pixels[offset] = 29;
                    pixels[offset + 1] = 40;
                    pixels[offset + 2] = 13;
                    pixels[offset + 3] = 228;
                }
            }
        }

        using Stream stream = bitmap.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
        bitmap.Invalidate();
        return bitmap;
    }

    private void ShowTopUpdaterPill(AppUpdateManifest manifest)
    {
        _availableAppUpdateManifest = manifest;
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => ShowTopUpdaterPill(manifest));
            return;
        }

        EnsureTopUpdaterPillAttached();
        if (_topUpdaterPill == null) return;

        StopTopUpdaterScramble();
        _topUpdaterRestarting = false;
        bool wasHidden = _topUpdaterPill.Visibility != Visibility.Visible;
        _topUpdaterPill.Visibility = Visibility.Visible;

        if (!_topUpdaterBusy)
        {
            ApplyTopUpdaterAvailableVisual(manifest);
        }

        if (wasHidden)
            AnimateLiquidPillEntrance(_topUpdaterPill);

        ScheduleTopUpdaterPassthroughRefresh();
    }

    private void ReattachTopUpdaterPillIfNeeded()
    {
        if (_availableAppUpdateManifest == null) return;
        EnsureTopUpdaterPillAttached();
        if (_topUpdaterPill != null)
        {
            _topUpdaterPill.Visibility = Visibility.Visible;
            ScheduleTopUpdaterPassthroughRefresh();
        }
    }


}
