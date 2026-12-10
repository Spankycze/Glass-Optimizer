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
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var apply = new Button { Content = "Použít RPM", IsEnabled = enabled };
        ApplyMaterialButtonAppearance(apply, primary: true);
        apply.Click += (_, _) =>
        {
            int rpm = (int)(Math.Round(state.Slider.Value / 50d) * 50d);
            FanProfile saved = FanProfileService.Load() with
            {
                TargetRpm = rpm,
                MotherboardPwm = false,
                CpuTempTargetEnabled = false
            };
            SafeTaskService.Forget(
                RunLianLiActionAsync(() =>
                {
                    LianLiSlInfinityService.SetAllFanRpm(rpm);
                    FanProfileService.Save(saved);
                }, $"Ventilátory nastaveny na {rpm} RPM • profil uložen"),
                "lianli", "Set fan RPM");
        };

        var pwm = new Button { Content = "Motherboard PWM", IsEnabled = enabled };
        ApplyPillButtonAppearance(pwm);
        pwm.Click += (_, _) =>
        {
            FanProfile saved = FanProfileService.Load() with
            {
                MotherboardPwm = true,
                CpuTempTargetEnabled = false
            };
            SafeTaskService.Forget(
                RunLianLiActionAsync(() =>
                {
                    LianLiSlInfinityService.SetAllMotherboardPwm();
                    FanProfileService.Save(saved);
                }, "Řízení předáno základní desce • profil uložen"),
                "lianli", "Enable motherboard PWM");
        };

        var auto65 = new Button
        {
            Content = profile.CpuTempTargetEnabled ? "AUTO 65 °C • ZAPNUTO" : "AUTO ≤65 °C",
            IsEnabled = enabled
        };
        ApplyMaterialButtonAppearance(auto65, primary: profile.CpuTempTargetEnabled);
        int auto65Busy = 0;
        auto65.Click += (_, _) =>
        {
            if (Interlocked.Exchange(ref auto65Busy, 1) != 0) return;
            int actionGeneration = _navigationGeneration;
            auto65.IsEnabled = false;
            SafeTaskService.Forget(ApplyAuto65Async(), "lianli", "Verified AUTO 65 toggle");

            async Task ApplyAuto65Async()
            {
                CancellationToken windowToken = _windowLifetimeCts.Token;
                try
                {
                    await EnsureLianLiSupportedAsync(windowToken).ConfigureAwait(false);
                    var result = await Task.Run(() =>
                    {
                        FanProfile current = FanProfileService.Load();
                        bool turnOn = !current.CpuTempTargetEnabled;
                        FanProfile saved = current with
                        {
                            CpuTempTargetEnabled = turnOn,
                            CpuTempTargetC = 65,
                            MotherboardPwm = false,
                            AutoCurveEnabled = false,
                            ChannelCurveEnabled = new[] { false, false, false, false }
                        };
                        FanProfileService.Save(saved);
                        FanProfile persisted = FanProfileService.Load();
                        if (persisted.CpuTempTargetEnabled != turnOn)
                            throw new InvalidOperationException("AUTO 65 °C read-back nepotvrdil uložený stav.");
                        if (turnOn)
                            FanProfileService.StartAgentIfNeeded();
                        return (TurnOn: turnOn, Saved: saved);
                    }, windowToken).ConfigureAwait(false);

                    if (windowToken.IsCancellationRequested) return;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (windowToken.IsCancellationRequested || actionGeneration != _navigationGeneration || _section != "lianli" || auto65.Parent == null) return;
                        auto65.Content = result.TurnOn ? "AUTO 65 °C • ZAPNUTO" : "AUTO ≤65 °C";
                        auto65.Background = result.TurnOn
                            ? (_darkTheme ? GlassAccentTintBrush() : ButtonVioletBrush())
                            : (_darkTheme ? GlassPanelBrush() : null);
                        auto65.BorderBrush = result.TurnOn
                            ? (_darkTheme ? GlassBorderStrongBrush() : ButtonVioletBorderBrush())
                            : (_darkTheme ? GlassEdgeBrush() : BorderThemeBrush());
                        auto65.Foreground = result.TurnOn
                            ? (_darkTheme ? TextPrimaryBrush() : OnAccentTextBrush())
                            : TextPrimaryBrush();
                        SetFanStatus(
                            result.TurnOn
                                ? "AUTO 65 °C aktivní • minimum 1620 RPM • otáčky se budou průběžně přizpůsobovat CPU teplotě"
                                : "AUTO 65 °C vypnuto • zůstává poslední nastavená rychlost",
                            true);
                    });
                }
                catch (OperationCanceledException) when (windowToken.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    LogService.Error("lianli", "AUTO 65 toggle failed", ex);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (actionGeneration == _navigationGeneration && _section == "lianli" && auto65.Parent != null)
                            SetFanStatus("AUTO 65 °C: " + ex.Message, false);
                    });
                }
                finally
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        Interlocked.Exchange(ref auto65Busy, 0);
                        if (actionGeneration == _navigationGeneration && _section == "lianli" && auto65.Parent != null) auto65.IsEnabled = enabled;
                    });
                }
            }
        };

        actions.Children.Add(apply);
        actions.Children.Add(pwm);
        actions.Children.Add(auto65);
        state.Body.Children.Add(actions);
    }

}
