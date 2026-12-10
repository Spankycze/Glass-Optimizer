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

    private StackPanel BuildFanRpmApplyPwmPhase(FanRpmSurfaceState state, bool enabled)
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
        actions.Children.Add(apply);
        actions.Children.Add(pwm);
        return actions;
    }

    private Button BuildFanRpmAuto65Phase(bool enabled, FanProfile profile)
    {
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
        return auto65;
    }
}

