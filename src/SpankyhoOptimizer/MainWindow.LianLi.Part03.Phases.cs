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

    private (StackPanel Body, ComboBox EffectBox, StackPanel ModeRow, int SelectedEffectIndex) BuildRgbStudioHeaderPhase(bool enabled, FanProfile profile)
    {
        var body = new StackPanel { Spacing = 12 };

        var header = new Grid { ColumnSpacing = 14 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });

        var effects = new StackPanel { Spacing = 8 };
        effects.Children.Add(new TextBlock { Text = "LIGHTING EFFECT", FontSize = 10.5, CharacterSpacing = 100, Foreground = AccentBrush() });

        var effectBox = new ComboBox { MinWidth = 260, IsEnabled = enabled };
        int selectedEffectIndex = 0;
        for (int i = 0; i < LianLiEffects.Length; i++)
        {
            LianLiEffect effect = LianLiEffects[i];
            effectBox.Items.Add($"{effect.Name}  •  {effect.Subtitle}");
            if (string.Equals(effect.Name, profile.EffectName, StringComparison.OrdinalIgnoreCase)) selectedEffectIndex = i;
        }
        effectBox.SelectedIndex = selectedEffectIndex;
        effects.Children.Add(effectBox);

        var modeStrip = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            Height = 76
        };
        var modeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };
        modeStrip.Content = modeRow;
        effects.Children.Add(modeStrip);
        header.Children.Add(effects);
        _lianLiPreviewA = LianLiEffects[selectedEffectIndex].PreviewA;
        _lianLiPreviewB = LianLiEffects[selectedEffectIndex].PreviewB;
        _lianLiPreviewAnimated = LianLiEffects[selectedEffectIndex].Animated;
        _lianLiPreviewPhase = 0;
        _lianLiPreviewBrush = new SolidColorBrush(ParseColor(_lianLiPreviewA));
        _lianLiRgbPreview = new Border
        {
            Height = 112,
            CornerRadius = new CornerRadius(14),
            Background = _darkTheme ? GlassSurfaceLowBrush() : SurfaceAltBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "Načítám fan preview…",
                FontSize = 11,
                Foreground = TextSecondaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(_lianLiRgbPreview, 1);
        header.Children.Add(_lianLiRgbPreview);
        body.Children.Add(header);
        return (body, effectBox, modeRow, selectedEffectIndex);
    }

    private (TextBox Hex, ComboBox Speed, ComboBox Brightness, ToggleSwitch Direction) BuildRgbStudioControlsPhase(StackPanel body, bool enabled, FanProfile profile)
    {
        var controls = new Grid { ColumnSpacing = 12 };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition());

        var hex = new TextBox { Header = "Barva", Text = profile.HexColor, PlaceholderText = "#RRGGBB", IsEnabled = enabled };
        controls.Children.Add(hex);

        var speed = new ComboBox { Header = "Rychlost efektu", SelectedIndex = Math.Clamp(profile.EffectSpeed, (byte)0, (byte)3), IsEnabled = enabled };
        speed.Items.Add("Velmi pomalu");
        speed.Items.Add("Pomalu");
        speed.Items.Add("Rychle");
        speed.Items.Add("Velmi rychle");
        Grid.SetColumn(speed, 1);
        controls.Children.Add(speed);

        var brightness = new ComboBox { Header = "Jas", IsEnabled = enabled };
        brightness.Items.Add("25 %");
        brightness.Items.Add("50 %");
        brightness.Items.Add("75 %");
        brightness.Items.Add("100 %");
        brightness.SelectedIndex = profile.BrightnessPercent switch { <= 25 => 0, <= 50 => 1, <= 75 => 2, _ => 3 };
        Grid.SetColumn(brightness, 2);
        controls.Children.Add(brightness);
        body.Children.Add(controls);

        var direction = new ToggleSwitch { Header = "Směr efektu", OffContent = "← Vlevo", OnContent = "Vpravo →", IsOn = profile.EffectDirection != 0, IsEnabled = enabled };
        NormalizeToggleAppearance(direction);
        body.Children.Add(direction);
        return (hex, speed, brightness, direction);
    }

    private (Border Surface, StackPanel ModeRow, ComboBox EffectBox) BuildRgbStudioActionsPhase(StackPanel body, ComboBox effectBox, StackPanel modeRow, int selectedEffectIndex, TextBox hex, ComboBox speed, ComboBox brightness, ToggleSwitch direction, bool enabled, FanProfile profile)
    {
        effectBox.SelectionChanged += (_, _) =>
        {
            int index = Math.Clamp(effectBox.SelectedIndex, 0, LianLiEffects.Length - 1);
            LianLiEffect effect = LianLiEffects[index];
            _lianLiPreviewA = effect.PreviewA;
            _lianLiPreviewB = effect.PreviewB;
            _lianLiPreviewAnimated = effect.Animated;
            _lianLiPreviewPhase = 0;
            Color previewA = ParseColor(effect.PreviewA);
            Color previewB = ParseColor(effect.PreviewB);
            if (_lianLiPreviewBrush != null) _lianLiPreviewBrush.Color = previewA;
            UpdateFanRingPreview(previewA, previewB);
        };
        effectBox.SelectedIndex = selectedEffectIndex;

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

