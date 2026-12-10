using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void RenderSectionErrorPhase(string key, string id, Exception ex, int generation)
    {
        if (generation != _navigationGeneration || !string.Equals(_section, key, StringComparison.OrdinalIgnoreCase))
        {
            LogService.Info("navigation",
                $"STALE_ERROR_SURFACE_BLOCKED section={key} gen={generation} currentGen={_navigationGeneration} currentSection={_section}");
            return;
        }

        ContentStack.Children.Clear(); TopActions.Children.Clear(); ActionBar.Visibility = Visibility.Collapsed;
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Sekci se nepodařilo načíst", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush() });
        panel.Children.Add(new TextBlock { Text = ex.Message + "  [ID " + id + "]", TextWrapping = TextWrapping.Wrap, Foreground = TextSecondaryBrush() });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var retry = new Button { Content = "Zkusit znovu" };
        ApplyPillButtonAppearance(retry);
        retry.Click += (_, _) =>
        {
            if (generation != _navigationGeneration ||
                !string.Equals(_section, key, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_lastNavigationErrorId, id, StringComparison.Ordinal))
                return;

            SafeTaskService.Forget(ShowSectionAsync(key), "navigation", "Retry " + key);
        };
        var copy = new Button { Content = "Kopírovat chybu" };
        ApplyPillButtonAppearance(copy);
        copy.Click += (_, _) =>
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText($"Spankyho Optimizer\nSekce: {key}\nID: {id}\nTyp: {ex.GetType().FullName}\nChyba: {ex.Message}\nStage: {StartupDiagnostics.LastStage}");
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        };
        actions.Children.Add(retry); actions.Children.Add(copy); panel.Children.Add(actions);
        ContentStack.Children.Add(new Border { Background = SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = new Thickness(_darkTheme ? 1.2 : 1), CornerRadius = new CornerRadius(16), Padding = new Thickness(20), Child = panel });
    }
}

