using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

    private (Grid Overlay, Button Secondary, Button Primary, Button? Close) RunRealDialogSetupPhase(int[] counters)
    {
        var overlay = CreateDialogOverlay(19995);
        var card = CreateDialogCard(520, 460, z: 36);
        var actions = DialogActions();
        var secondary = StyledDialogButton("Zrušit", false, () =>
        {
            counters[0]++;
            return Task.CompletedTask;
        });
        var primary = StyledDialogButton("Použít", true, () =>
        {
            counters[1]++;
            return Task.CompletedTask;
        });
        actions.Children.Add(secondary);
        actions.Children.Add(primary);
        card.Child = actions;

        Button? close = MountDialog(overlay, card, () =>
        {
            counters[2]++;
            UnmountDialog(overlay);
        });

        if (close == null)
            throw new InvalidOperationException("Real dialog keyboard smoke close button missing.");
        return (overlay, secondary, primary, close);
    }
}

