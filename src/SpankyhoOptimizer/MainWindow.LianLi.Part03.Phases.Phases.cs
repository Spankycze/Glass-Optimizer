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

    private (Border Surface, StackPanel ModeRow, ComboBox EffectBox) BuildRgbStudioActionsTailPhase(StackPanel body, ComboBox effectBox, StackPanel modeRow, TextBox hex, ComboBox speed, ComboBox brightness, ToggleSwitch direction, bool enabled)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var apply = new Button { Content = "Použít efekt", IsEnabled = enabled };
        ApplyMaterialButtonAppearance(apply, primary: true);
        apply.Click += (_, _) =>
        {
            int index = Math.Clamp(effectBox.SelectedIndex, 0, LianLiEffects.Length - 1);
            LianLiEffect effect = LianLiEffects[index];
            if (!TryParseRgb(hex.Text, out byte r, out byte g, out byte b))
            {
                SetFanStatus("Neplatná RGB barva. Použij #RRGGBB.", false);
                return;
            }
            int brightnessValue = new[] { 25, 50, 75, 100 }[Math.Max(0, brightness.SelectedIndex)];
            byte speedValue = (byte)Math.Max(0, speed.SelectedIndex);
            byte directionValue = direction.IsOn ? (byte)1 : (byte)0;

            FanProfile saved = FanProfileService.Load() with
            {
                ArgbSync = false,
                EffectName = effect.Name,
                EffectMode = effect.Mode,
                EffectSpeed = speedValue,
                EffectDirection = directionValue,
                HexColor = hex.Text.ToUpperInvariant(),
                BrightnessPercent = brightnessValue
            };
            SafeTaskService.Forget(
                RunLianLiActionAsync(
                    () =>
                    {
                        LianLiSlInfinityService.SetAllEffect(effect.Mode, speedValue, directionValue, r, g, b, brightnessValue);
                        FanProfileService.Save(saved);
                    },
                    $"{effect.Name} • {hex.Text.ToUpperInvariant()} • {brightnessValue} % • profil uložen"),
                "lianli", "Apply RGB effect");
        };
        var sync = new Button { Content = "ARGB Sync z desky", IsEnabled = enabled };
        ApplyPillButtonAppearance(sync);
        sync.Click += (_, _) =>
        {
            FanProfile saved = FanProfileService.Load() with { ArgbSync = true };
            SafeTaskService.Forget(
                RunLianLiActionAsync(() =>
                {
                    LianLiSlInfinityService.SetArgbSync(true);
                    FanProfileService.Save(saved);
                }, "ARGB sync zapnut • profil uložen"),
                "lianli", "Enable ARGB sync");
        };

        actions.Children.Add(apply);
        actions.Children.Add(sync);
        body.Children.Add(actions);

        Border surface = BuildSectionSurface(
            "usb",
            "RGB Studio",
            $"{LianLiEffects.Length} režimů • skutečný fan preview • zóny • rychlost • směr • jas",
            body);
        return (surface, modeRow, effectBox);
    }
}

