using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static async Task SaveAiRuntimeConfigVerified(
        Func<AiSystemRuntimeConfig, AiSystemRuntimeConfig> update,
        Func<AiSystemRuntimeConfig, bool> readBack,
        bool requested,
        bool restartAgent = false)
    {
        await AiScopeSaveGate.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                AiSystemRuntimeConfig? original = null;
                AiSystemRuntimeConfig actualConfig = AiSystemResourceManagerService.UpdateConfig(current =>
                {
                    original = current;
                    return update(current);
                });
                bool actual = readBack(actualConfig);
                if (actual != requested)
                    throw new InvalidOperationException(
                        $"AI Runtime config read-back nesouhlasí. Požadováno={requested}, skutečnost={actual}.");
                if (actualConfig == original)
                    return; // Idempotent: neither JSON rewrite nor agent startup.
                if (restartAgent) FanProfileService.StartAgentIfNeeded();
            });
        }
        finally { AiScopeSaveGate.Release(); }
    }

    // No collapsible panels anywhere on the AI Runtime page. Flat headings,
    // slim padding and always-visible content match the modern Windows toggles.
    private Border BuildAiRuntimeFlatCard(string title, string subtitle,
        UIElement content, bool expanded = false)
    {
        var body = new StackPanel { Spacing = 7 };
        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
            body.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = TextSecondaryBrush()
            });
        body.Children.Add(content);
        return BuildDashboardCard(body, new Thickness(12, 10, 12, 10));
    }

    private Border BuildRuntimeToggleRow(
        string title,
        string description,
        bool initialValue,
        Func<bool, Task> onChanged)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        text.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = TextSecondaryBrush()
        });
        grid.Children.Add(text);

        var toggle = new ToggleSwitch
        {
            IsOn = initialValue,
            OnContent = "AUTO",
            OffContent = "OFF",
            VerticalAlignment = VerticalAlignment.Center
        };
        NormalizeToggleAppearance(toggle);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, title);
        bool suppressToggle = false;
        bool busy = false;
        bool lastAccepted = initialValue;
        toggle.Toggled += (_, _) =>
        {
            if (suppressToggle) return;
            if (busy)
            {
                suppressToggle = true;
                try { toggle.IsOn = lastAccepted; }
                finally { suppressToggle = false; }
                return;
            }

            bool requested = toggle.IsOn;
            SafeTaskService.Forget(ApplyAsync(), "ai-runtime", "Verified runtime toggle " + title);

            async Task ApplyAsync()
            {
                busy = true;
                toggle.IsEnabled = false;
                try
                {
                    await onChanged(requested);
                    lastAccepted = requested;
                    LogService.Info("ai-runtime", $"RUNTIME_TOGGLE_OK title={title} requested={requested}");
                }
                catch (Exception ex)
                {
                    suppressToggle = true;
                    try { toggle.IsOn = lastAccepted; }
                    finally { suppressToggle = false; }
                    LogService.Error("ai-runtime", $"RUNTIME_TOGGLE_FAIL title={title} requested={requested}", ex);
                    try
                    {
                        await ShowMessageAsync(title, ex.Message);
                    }
                    finally
                    {
                        // The write may have succeeded before a restore/agent failure.
                        // Reload persisted state even if the error dialog itself fails.
                        if (_section == "ai-runtime")
                            await RefreshAiRuntimePageAsync();
                    }
                }
                finally
                {
                    toggle.IsEnabled = true;
                    busy = false;
                }
            }
        };
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return new Border
        {
            Background = null,
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(4, 7, 4, 7),
            Child = grid
        };
    }

    private Border BuildRuntimeScopeRow(string title, string description, string badgeText)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { Spacing = 3 };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        text.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = TextSecondaryBrush()
        });
        grid.Children.Add(text);

        var badge = Badge(badgeText, badgeText == "GUARDED" ? "SpankyWarningBrush" : "SpankySuccessBrush");
        Grid.SetColumn(badge, 1);
        grid.Children.Add(badge);

        return new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = grid
        };
    }
}
