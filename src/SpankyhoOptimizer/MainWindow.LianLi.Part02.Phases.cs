using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;
using Windows.UI;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class FanRpmSurfaceState
    {
        internal StackPanel Body { get; set; } = null!;
        internal Slider Slider { get; set; } = null!;
    }

    private void BuildFanRpmTop(FanRpmSurfaceState state, bool enabled, FanProfile profile)
    {
        int initialRpm = Math.Clamp(profile.TargetRpm, LianLiSlInfinityService.MinimumSafeRpm, LianLiSlInfinityService.MaximumRpm);
        state.Body = new StackPanel { Spacing = 13 };

        var top = new Grid { ColumnSpacing = 14 };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rpmInfo = new StackPanel { Spacing = 2 };
        rpmInfo.Children.Add(new TextBlock { Text = "Cílové otáčky", Foreground = TextSecondaryBrush(), FontSize = 11 });
        _lianLiTargetRpmText = new TextBlock { Text = $"{initialRpm} RPM", FontSize = 29, FontWeight = FontWeights.Bold, Foreground = TextPrimaryBrush() };
        rpmInfo.Children.Add(_lianLiTargetRpmText);
        top.Children.Add(rpmInfo);

        var maxBadge = new Border
        {
            Padding = new Thickness(12, 7, 12, 7),
            CornerRadius = new CornerRadius(9),
            Background = _darkTheme ? GlassSurfaceLowBrush() : SurfaceAltBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = "MAX 2100 RPM", FontWeight = FontWeights.SemiBold, Foreground = AccentBrush() }
        };
        Grid.SetColumn(maxBadge, 1);
        top.Children.Add(maxBadge);
        state.Body.Children.Add(top);

        state.Slider = new Slider
        {
            Minimum = LianLiSlInfinityService.MinimumSafeRpm,
            Maximum = LianLiSlInfinityService.MaximumRpm,
            Value = initialRpm,
            StepFrequency = 50,
            IsEnabled = enabled
        };
        state.Slider.ValueChanged += (_, e) =>
        {
            int rpm = (int)(Math.Round(e.NewValue / 50d) * 50d);
            if (_lianLiTargetRpmText != null) _lianLiTargetRpmText.Text = $"{rpm} RPM";
        };
        state.Body.Children.Add(state.Slider);

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var preset in new[] { ("Silent", 700), ("Balanced", 1100), ("Performance", 1600), ("MAX", 2100) })
        {
            var button = new Button { Content = $"{preset.Item1}  {preset.Item2} RPM", Tag = preset.Item2, IsEnabled = enabled };
            ApplyPillButtonAppearance(button);
            button.Click += (_, _) => state.Slider.Value = (int)button.Tag;
            presets.Children.Add(button);
        }
        state.Body.Children.Add(presets);

        var liveGrid = new Grid { ColumnSpacing = 8 };
        for (int i = 0; i < 4; i++) liveGrid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 4; i++)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = $"KANÁL {i + 1}", FontSize = 10.5, CharacterSpacing = 90, Foreground = AccentBrush() });
            var rpmText = new TextBlock { Text = "— RPM", FontSize = 19, FontWeight = FontWeights.Bold, Foreground = TextPrimaryBrush() };
            _lianLiRpmTexts[i] = rpmText;
            stack.Children.Add(rpmText);
            var card = new Border
            {
                Padding = new Thickness(11, 8, 11, 8),
                CornerRadius = new CornerRadius(9),
                Background = _darkTheme ? GlassSurfaceLowBrush() : SurfaceAltBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(1),
                Child = stack
            };
            Grid.SetColumn(card, i);
            liveGrid.Children.Add(card);
        }
        state.Body.Children.Add(liveGrid);
    }

    private void BuildFanRpmActions(FanRpmSurfaceState state, bool enabled, FanProfile profile)
    {
        var actions = BuildFanRpmApplyPwmPhase(state, enabled);
        var auto65 = BuildFanRpmAuto65Phase(enabled, profile);
        actions.Children.Add(auto65);
        state.Body.Children.Add(actions);
    }

}
