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

    private async Task RunNestedDialogFocusRestoreSmokeAsyncPhase()
    {
        var origin = new Button
        {
            Content = "Nested focus origin",
            Width = 160,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 40, 4, 4)
        };
        EnsureAccessibleButton(origin, "Nested focus origin");
        Canvas.SetZIndex(origin, 19990);
        RootGrid.Children.Add(origin);

        if (!origin.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Nested focus origin could not receive focus.");
        await Task.Delay(30);

        var overlayA = CreateDialogOverlay(19991);
        var cardA = CreateDialogCard(500, 440, z: 36);
        var actionsA = DialogActions();
        var primaryA = StyledDialogButton("Dialog A", true, () => Task.CompletedTask);
        actionsA.Children.Add(primaryA);
        cardA.Child = actionsA;
        MountDialog(overlayA, cardA, () => UnmountDialog(overlayA));
        await Task.Delay(100);
        if (!primaryA.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog A primary could not receive focus.");
        await Task.Delay(50);
        if (!ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), primaryA))
            throw new InvalidOperationException("Dialog A primary did not retain focus before opening dialog B.");

        var overlayB = CreateDialogOverlay(19992);
        var cardB = CreateDialogCard(480, 420, z: 36);
        var actionsB = DialogActions();
        var primaryB = StyledDialogButton("Dialog B", true, () => Task.CompletedTask);
        actionsB.Children.Add(primaryB);
        cardB.Child = actionsB;
        MountDialog(overlayB, cardB, () => UnmountDialog(overlayB));
        if (!primaryB.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog B primary could not receive focus.");
        await Task.Delay(40);

        UnmountDialog(overlayB);
        await Task.Delay(100);
        object? afterB = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(afterB, primaryA))
            throw new InvalidOperationException("Closing nested dialog B did not restore focus to dialog A.");

        UnmountDialog(overlayA);
        await Task.Delay(100);
        object? afterA = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(afterA, origin))
            throw new InvalidOperationException("Closing dialog A did not restore focus to the original control.");

        RootGrid.Children.Remove(origin);
        LogService.Info("visual-qa", "NESTED_DIALOG_FOCUS_RESTORE_OK");
    }
}

