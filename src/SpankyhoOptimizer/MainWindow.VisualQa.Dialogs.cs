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
    private async Task RunDialogRestoreEdgeCasesSmokeAsync()
    {
        async Task RunCaseAsync(string name, Action<Button>? mutateOrigin, bool externalRemove = false)
        {
            var origin = new Button
            {
                Content = "Restore edge " + name,
                Width = 150,
                Height = 28,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4, 76, 4, 4)
            };
            EnsureAccessibleButton(origin, "Restore edge " + name);
            Canvas.SetZIndex(origin, 19980);
            RootGrid.Children.Add(origin);

            if (!origin.Focus(FocusState.Programmatic))
                throw new InvalidOperationException($"{name}: origin could not receive focus.");
            await Task.Delay(30);

            var overlay = CreateDialogOverlay(19981);
            var card = CreateDialogCard(460, 400, z: 36);
            card.Child = StyledDialogButton("Edge dialog", true, () => Task.CompletedTask);
            MountDialog(overlay, card, () => UnmountDialog(overlay));
            await Task.Delay(80);

            mutateOrigin?.Invoke(origin);

            if (externalRemove)
            {
                if (RootGrid.Children.Contains(overlay))
                    RootGrid.Children.Remove(overlay);
            }
            else
            {
                UnmountDialog(overlay);
                UnmountDialog(overlay);
            }

            await Task.Delay(100);

            if (_dialogFocusRestore.ContainsKey(overlay))
                throw new InvalidOperationException($"{name}: focus restore entry leaked.");

            if (externalRemove && RootGrid.Children.Contains(overlay))
                throw new InvalidOperationException($"{name}: overlay still attached after external remove.");

            if (origin.IsLoaded &&
                origin.IsEnabled &&
                origin.Visibility == Visibility.Visible &&
                origin.XamlRoot != null)
            {
                object? focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
                if (!externalRemove && !ReferenceEquals(focused, origin))
                    throw new InvalidOperationException($"{name}: valid origin did not regain focus.");
            }

            if (RootGrid.Children.Contains(origin))
                RootGrid.Children.Remove(origin);
        }

        await RunCaseAsync("double-unmount", null);
        await RunCaseAsync("disabled-origin", b => b.IsEnabled = false);
        await RunCaseAsync("collapsed-origin", b => b.Visibility = Visibility.Collapsed);
        await RunCaseAsync("detached-origin", b => RootGrid.Children.Remove(b));
        await RunCaseAsync("external-overlay-remove", null, externalRemove: true);

        if (_dialogFocusRestore.Count != 0)
            throw new InvalidOperationException($"Focus restore dictionary leak count={_dialogFocusRestore.Count}.");

        LogService.Info("visual-qa", "DIALOG_RESTORE_EDGE_CASES_OK cases=5");
    }

    private async Task RunDialogChurnSmokeAsync()
    {
        var origin = new Button
        {
            Content = "Dialog churn origin",
            Width = 160,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 112, 4, 4)
        };
        EnsureAccessibleButton(origin, "Dialog churn origin");
        Canvas.SetZIndex(origin, 19970);
        RootGrid.Children.Add(origin);

        if (!origin.Focus(FocusState.Programmatic))
            throw new InvalidOperationException("Dialog churn origin could not receive focus.");
        await Task.Delay(30);

        int baselineChildren = RootGrid.Children.Count;
        for (int i = 0; i < 20; i++)
        {
            var overlay = CreateDialogOverlay(19971 + i);
            var card = CreateDialogCard(440, 380, z: 36);
            var action = StyledDialogButton("Churn " + i, true, () => Task.CompletedTask);
            card.Child = action;
            MountDialog(overlay, card, () => UnmountDialog(overlay));
            await Task.Delay(10);

            UnmountDialog(overlay);
            UnmountDialog(overlay);
            await Task.Delay(10);

            if (RootGrid.Children.Contains(overlay))
                throw new InvalidOperationException($"Dialog churn overlay leaked at iteration {i}.");
            if (_dialogFocusRestore.ContainsKey(overlay))
                throw new InvalidOperationException($"Dialog churn focus entry leaked at iteration {i}.");
        }

        await Task.Delay(120);

        if (_dialogFocusRestore.Count != 0)
            throw new InvalidOperationException($"Dialog churn left focus restore entries={_dialogFocusRestore.Count}.");
        if (RootGrid.Children.Count != baselineChildren)
            throw new InvalidOperationException($"Dialog churn child-count drift baseline={baselineChildren} current={RootGrid.Children.Count}.");

        object? restored = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (!ReferenceEquals(restored, origin))
            throw new InvalidOperationException("Dialog churn did not restore focus to origin.");

        RootGrid.Children.Remove(origin);
        LogService.Info("visual-qa", "DIALOG_CHURN_SMOKE_OK iterations=20");
    }

    private async Task<bool> WaitForFocusAsync(DependencyObject expected, int timeoutMs = 400)
    {
        int steps = Math.Max(1, timeoutMs / 10);
        for (int i = 0; i < steps; i++)
        {
            if (RootGrid.XamlRoot != null &&
                ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), expected))
                return true;
            await Task.Delay(10);
        }
        return RootGrid.XamlRoot != null &&
               ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot), expected);
    }

    private async Task<bool> FocusControlAsync(Control control, int timeoutMs = 400)
    {
        int steps = Math.Max(1, timeoutMs / 10);
        for (int i = 0; i < steps; i++)
        {
            control.Focus(FocusState.Programmatic);
            if (await WaitForFocusAsync(control, 20))
                return true;
            await Task.Delay(10);
        }
        return false;
    }


}
