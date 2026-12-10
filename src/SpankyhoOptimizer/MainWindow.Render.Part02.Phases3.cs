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

    private void BuildSubSelectorPhase(string section, string[] options)
    {
        SubSelectorHost.Visibility = Visibility.Visible;
        if (!_subSelectorCache.TryGetValue(section, out var buttons))
        {
            buttons = new Button[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                string opt = options[i];
                var button = new Button { Content = opt, Tag = opt };
                ApplyPillButtonAppearance(button);
                button.Click += delegate
                {
                    SafeTaskService.Forget(NavigateSubSectionFromUiAsync(section, opt), "navigation", "Open sub-section " + opt);
                };
                buttons[i] = button;
            }
            _subSelectorCache[section] = buttons;
        }

        foreach (var button in buttons)
        {
            bool active = string.Equals(button.Tag as string, _sub, StringComparison.Ordinal);
            if (active)
            {
                button.Background = UiBrush("SpankyAccentBrush");
                button.Foreground = OnAccentTextBrush();
            }
            else
            {
                button.Background = ButtonVioletSoftBrush();
                button.Foreground = TextPrimaryBrush();
            }
            SubSelectorHost.Children.Add(button);
        }
    }
}

