using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildDeferredSettingsGlassUiPhase(StackPanel root)
    {
            UiMotionSettingsService.RefreshSystemPreference();
             var motion = new ToggleSwitch { Header = LanguageService.Text("iOS 27 animace", "iOS 27 motion"), IsOn = UiMotionSettingsService.Enabled, OnContent = LanguageService.Text("Zapnuto", "On"), OffContent = LanguageService.Text("Vypnuto", "Off") };
            NormalizeToggleAppearance(motion);
            bool suppressProgrammaticMotionToggle = false;
            motion.Toggled += (_, _) =>
            {
                if (suppressProgrammaticMotionToggle) return;
                SafeTaskService.Forget(
                    ApplyVerifiedImmediateToggleAsync(motion, UiMotionSettingsService.SetEnabled,
                         () => UiMotionSettingsService.Enabled, "settings", LanguageService.Text("iOS 27 animace", "iOS 27 motion")),
                    "settings", "Verified UI motion toggle");
            };
            var theme = new StackPanel { Spacing = 10 };
            theme.Children.Add(new TextBlock
            {
                Text = UiMotionSettingsService.SystemAnimationsEnabled
                    ? "Motion Engine: Micro 110 ms • Normal 170 ms • Popup 220 ms • GPU Composition"
                    : "Motion Engine je omezený nastavením Windows Reduce Motion.",
                Foreground = TextSecondaryBrush(),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            });
             theme.Children.Add(new TextBlock
             {
                Text = "Glass vzhled s volitelným plným tmavým tématem • modrobílé ovládací prvky",
                Foreground = TextSecondaryBrush(),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
             });
            var themeOptions = new[]
            {
                AppThemePreference.Dark,
                AppThemePreference.SolidDark
            };
            var themePicker = new ComboBox
            {
                 Header = LanguageService.Text("Téma aplikace", "Application theme"),
             ItemsSource = new[] { LanguageService.Text("Glass (průhledné)", "Glass (transparent)"), LanguageService.Text("Solid Dark (lehce průhledné)", "Solid Dark (lightly translucent)") },
                SelectedIndex = System.Array.IndexOf(themeOptions, _themePreference),
                MinWidth = 220,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            if (themePicker.SelectedIndex < 0) themePicker.SelectedIndex = 0;
             AutomationProperties.SetName(themePicker, LanguageService.Text("Téma aplikace", "Application theme"));
             AutomationProperties.SetHelpText(themePicker, LanguageService.Text("Vybere výrazně průhledný Glass vzhled nebo méně průhledný Solid Dark.", "Choose transparent Glass or lightly translucent Solid Dark."));
            themePicker.SelectionChanged += (_, _) =>
            {
                int selectedIndex = themePicker.SelectedIndex;
                if ((uint)selectedIndex >= (uint)themeOptions.Length) return;
                SafeTaskService.Forget(
                    SelectThemePreviewAsync(themeOptions[selectedIndex]),
                    "settings",
                    "Application theme selection");
            };
            theme.Children.Add(themePicker);
            var motionRow = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 6, 0, 6) };
            motionRow.ColumnDefinitions.Add(new ColumnDefinition());
            motionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
             motionRow.Children.Add(new TextBlock { Text = LanguageService.Text("iOS 27 animace", "iOS 27 motion"), Foreground = TextPrimaryBrush(), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            motion.Header = null;
             Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(motion, LanguageService.Text("iOS 27 animace", "iOS 27 motion"));
            Grid.SetColumn(motion, 1);
            motionRow.Children.Add(motion);
            theme.Children.Add(motionRow);
            theme.Children.Add(BuildVerifiedMotionResetButton(
                motion,
                () => UiMotionSettingsService.Enabled,
                UiMotionSettingsService.SetEnabled,
                verified =>
                {
                    suppressProgrammaticMotionToggle = true;
                    try { if (motion.IsOn != verified) motion.IsOn = verified; }
                    finally { suppressProgrammaticMotionToggle = false; }
                },
                async ex =>
                {
                    LogService.Error("settings", "Glass UI animation reset failed", ex);
                    await ShowMessageAsync("Glass UI animace", ex.Message);
                }));
             var language = new ComboBox
             {
                 Header = LanguageService.Text("Jazyk aplikace", "Application language"),
                  ItemsSource = LanguageService.Options,
                 SelectedIndex = LanguageService.IsEnglish ? 1 : 0,
                 MinWidth = 220,
                 HorizontalAlignment = HorizontalAlignment.Left
             };
             language.SelectionChanged += (_, _) =>
             {
                 if (language.SelectedIndex is < 0 or > 1) return;
                 LanguageService.Set(language.SelectedIndex == 1 ? UiLanguage.English : UiLanguage.Czech);
                 _ = ShowMessageAsync(LanguageService.Text("Jazyk uložen", "Language saved"), LanguageService.Text("Nový jazyk se použije při dalším otevření nastavení.", "The new language will apply when Settings is opened again."));
             };
             theme.Children.Add(language);
             root.Children.Add(LanguageService.IsEnglish
                 ? BuildSectionSurface("settings", "Glass UI", "Interface motion", theme)
                 : BuildSectionSurface("settings", "Glass UI", "Animace rozhraní", theme));
    }
}

