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
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border CreateTweakCardPhase(TweakDefinition t, bool neutralChrome, TweakPolicyInfo policy, Grid grid, StackPanel text, Border stateBadge, Border verdict)
    {
        text.Children.Add(new TextBlock { Text = t.Description, FontSize = UseCompactSectionChrome ? 12.5 : 12, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap, MaxLines = UseCompactSectionChrome ? 0 : 2, TextTrimming = UseCompactSectionChrome ? TextTrimming.None : TextTrimming.CharacterEllipsis, MaxWidth = 1100 });
        var meta = new TextBlock { Text = _tweakViewMode == TweakViewMode.Diagnostics || !t.IsLoaded ? policy.Detail : TweakVerificationMeta(t), FontSize = 10.8, Foreground = TextSecondaryBrush(), Tag = "meta", TextWrapping = TextWrapping.Wrap };
        text.Children.Add(meta);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var toggleState = new TextBlock { Text = t.Pending ? "ON" : "OFF", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = ClassicToggleStateBrush(t.Pending, neutralChrome), VerticalAlignment = VerticalAlignment.Center, Tag = "toggleState", Margin = new Thickness(0, 0, 3, 0) };
        Grid.SetColumn(toggleState, 2); grid.Children.Add(toggleState);
        var toggle = new ToggleSwitch { IsOn = t.Pending, Tag = t, IsEnabled = policy.CanEdit && !t.IsBusy, VerticalAlignment = VerticalAlignment.Center, OffContent = "", OnContent = "", MinWidth = 50 };
        NormalizeToggleAppearance(toggle);
        AutomationProperties.SetName(toggle, t.Name);
        toggle.Toggled += delegate
        {
            var live = TweakPolicyService.Evaluate(t, _tweakViewMode);
            bool editable = live.CanEdit && t.IsLoaded && !t.IsBusy;
            if (!editable && toggle.IsOn != t.Pending)
            {
                // Do not let a denied or in-flight edit leave a false visual
                // ON/OFF state. The second Toggled callback sees equality
                // and does not write to the model.
                toggle.IsOn = t.Pending;
            }
            else if (editable && t.Pending != toggle.IsOn)
            {
                t.Pending = toggle.IsOn;
                if (grid.Tag is ClassicTweakCardRefs refs)
                    refs.UserWritebacks++;
                QueueDirtyStateRefresh();
            }

            string actual = t.Pending ? "ON" : "OFF";
            if (!string.Equals(toggleState.Text, actual, StringComparison.Ordinal))
                toggleState.Text = actual;
            toggleState.Foreground = ClassicToggleStateBrush(t.Pending, neutralChrome);
        };
        Grid.SetColumn(toggle, 3); grid.Children.Add(toggle);
        grid.Tag = new ClassicTweakCardRefs(
            toggle,
            toggleState,
            meta,
            stateBadge,
            (TextBlock)stateBadge.Child,
            verdict,
            (TextBlock)verdict.Child,
            neutralChrome);
        var row = new Border { Tag = t, Background = UseCompactSectionChrome ? (_darkTheme ? GlassSurfaceLowBrush() : SurfaceAltBrush()) : SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = UseCompactSectionChrome ? new Thickness(0,0,0,1) : new Thickness(1), CornerRadius = new CornerRadius(UseCompactSectionChrome ? 0 : 12), Margin = new Thickness(0, 0, 0, UseCompactSectionChrome ? 0 : 7), Padding = UseCompactSectionChrome ? new Thickness(12,16,12,16) : new Thickness(14, 10, 14, 10), Child = grid };
        if (!UseNeutralSectionChrome) AttachHoverMotion(row, 1.002f); ToolTipService.SetToolTip(row, policy.Detail);
        return row;
    }
}
