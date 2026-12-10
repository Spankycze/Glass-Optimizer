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

    private void StartTopUpdaterRestartScramblePhase(string target, string glyphPool, Microsoft.UI.Xaml.DispatcherTimer timer)
    {
        timer.Tick += (_, _) =>
        {
            if (!_topUpdaterRestarting || _topUpdaterStatusText == null || _windowLifetimeCts.IsCancellationRequested)
            {
                StopTopUpdaterScramble();
                return;
            }

            _topUpdaterScrambleStep++;
            int revealed = Math.Min(target.Length, _topUpdaterScrambleStep);
            if (revealed >= target.Length)
            {
                _topUpdaterStatusText.Text = target;
                StopTopUpdaterScramble();
                return;
            }

            char scrambleChar = glyphPool[_topUpdaterScrambleStep % glyphPool.Length];
            _topUpdaterStatusText.Text = target[..revealed] + scrambleChar;
        };
        _topUpdaterScrambleTimer = timer;
        timer.Start();
    }
}
