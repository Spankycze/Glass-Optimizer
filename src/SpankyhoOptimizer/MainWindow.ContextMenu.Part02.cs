using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Border ContextMenuToggleRow(string title, string description, ToggleSwitch toggle, string? badge = null)
    {
        // Custom WinUI theme can make ToggleSwitch hit-testing unreliable.
        // The whole row owns the click; the switch is display-only and IsOn change still raises Toggled.
        NormalizeToggleAppearance(toggle);
        toggle.IsHitTestVisible = false;

        var text = new StackPanel { Spacing = 2 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(badge))
            titleRow.Children.Add(new TextBlock
            {
                Text = badge,
                FontSize = 10.5,
                Foreground = TextSecondaryBrush(),
                VerticalAlignment = VerticalAlignment.Center
            });
        text.Children.Add(titleRow);
        text.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        var row = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.2 : 1),
            CornerRadius = new CornerRadius(UseGlassChrome ? 18 : 10),
            Padding = new Thickness(UseGlassChrome ? 14 : 12, UseGlassChrome ? 11 : 9, UseGlassChrome ? 14 : 12, UseGlassChrome ? 11 : 9),
            Child = grid
        };
        row.Tapped += (_, _) =>
        {
            // The row itself remains hit-testable while an async registry
            // change disables its switch. Never queue conflicting toggles.
            if (toggle.IsEnabled) toggle.IsOn = !toggle.IsOn;
        };
        return row;
    }

    private readonly HashSet<ToggleSwitch> _verifiedImmediateToggleBusy = new();

    private async Task ApplyVerifiedImmediateToggleAsync(
        ToggleSwitch toggle, Action<bool> setter, Func<bool> getter, string area, string name,
        bool offloadPersistence = false)
    {
        if (!_verifiedImmediateToggleBusy.Add(toggle)) return;
        bool requested = toggle.IsOn;
        try
        {
            toggle.IsEnabled = false;
            // Only the Guard's file-backed consent uses this branch. An
            // exclusive cross-process lease may take up to ~1.3 s; never
            // hold the WinUI dispatcher while waiting for another process.
            bool actual;
            if (offloadPersistence)
            {
                actual = await Task.Run(() =>
                {
                    setter(requested);
                    return getter();
                });
            }
            else
            {
                setter(requested);
                actual = getter();
            }
            if (actual != requested)
                throw new InvalidOperationException($"{name}: read-back nesouhlasí. Požadováno={requested}, skutečnost={actual}.");
            if (toggle.IsOn != actual) toggle.IsOn = actual;
            LogService.Info(area, $"VERIFIED_TOGGLE_OK name={name} requested={requested} actual={actual}");
        }
        catch (Exception ex)
        {
            bool actual = offloadPersistence ? await Task.Run(getter) : getter();
            if (toggle.IsOn != actual) toggle.IsOn = actual;
            LogService.Error(area, $"VERIFIED_TOGGLE_FAIL name={name} requested={requested} actual={actual}", ex);
            await ShowMessageAsync(name, ex.Message);
        }
        finally
        {
            toggle.IsEnabled = true;
            _verifiedImmediateToggleBusy.Remove(toggle);
        }
    }

    private async Task ApplyContextToggleAsync(ContextMenuUiState state, ToggleSwitch toggle,
        Action<bool> setter, Func<bool> getter, bool restartExplorer)
    {
        // Programmatic refreshes may raise Toggled. Never leave the switch showing a state
        // that was not actually applied; snap it back to the verified backing state.
        if (state.Busy)
        {
            bool actualBusyState = getter();
            if (toggle.IsOn != actualBusyState) toggle.IsOn = actualBusyState;
            return;
        }
        bool requested = toggle.IsOn;
        await _contextMenuToggleGate.WaitAsync();
        state.Busy = true;
        SetContextMenuTogglesEnabled(state, false);
        try
        {
            setter(requested);
            bool actual = getter();
            LogService.Info("ui", $"CONTEXT_MENU_TOGGLE requested={requested} actual={actual}");

            if (actual != requested)
                throw new InvalidOperationException($"Context Menu read-back nesouhlasí. Požadováno: {requested}, skutečnost: {actual}.");

            if (toggle.IsOn != actual) toggle.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;

            if (restartExplorer)
            {
                await WindowsActions.RestartExplorerAsync();
                bool postRestart = getter();
                if (postRestart != requested)
                    throw new InvalidOperationException($"Context Menu stav se po restartu Exploreru změnil. Požadováno: {requested}, skutečnost: {postRestart}.");
                if (toggle.IsOn != postRestart) toggle.IsOn = postRestart;
                _contextMenuUiCacheAt = DateTime.UtcNow;
                LogService.Info("ui", $"CONTEXT_MENU_POST_RESTART requested={requested} actual={postRestart}");
            }
        }
        catch (Exception ex)
        {
            bool actual = getter();
            if (toggle.IsOn != actual) toggle.IsOn = actual;
            _contextMenuUiCacheAt = DateTime.UtcNow;
            LogService.Error("ui", $"Context Menu toggle failed requested={requested} actual={actual}", ex);
            await ShowMessageAsync("Context Menu", ex.Message);
        }
        finally
        {
            SetContextMenuTogglesEnabled(state, true);
            state.Busy = false;
            _contextMenuToggleGate.Release();
        }
    }


}
