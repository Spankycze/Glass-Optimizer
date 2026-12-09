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

    // User selecting an already active fixed palette must not rebuild the whole
    // shell, invalidate twenty page caches or write the same registry value.
    // System theme is deliberately excluded: reselecting it can re-read a new
    // Windows light/dark preference. Explicit reset/QA still call ChangeThemeAsync.
    private Task SelectThemePreviewAsync(AppThemePreference preference)
    {
        if (preference == _themePreference && preference != AppThemePreference.System)
            return Task.CompletedTask;
        return ChangeThemeAsync(preference);
    }

    // Shared by the real Settings button and a strictly isolated UI smoke.
    // The caller provides the verified persistence backend and a guarded
    // visual update: tests never read/write the user's motion.txt setting.
    private Button BuildVerifiedMotionResetButton(
        ToggleSwitch motion,
        Func<bool> read,
        Action<bool> write,
        Action<bool> showVerifiedState,
        Func<Exception, Task> showError)
    {
        Button button = QuickButton("Obnovit výchozí animace", async () =>
        {
            if (!motion.IsEnabled) return;
            try
            {
                if (!read()) write(true);
                bool verified = read();
                if (!verified)
                    throw new InvalidOperationException("Obnovu animací se nepodařilo ověřit.");
                showVerifiedState(verified);
            }
            catch (Exception ex)
            {
                await showError(ex);
            }
        });
        // Keep a stable assistive-technology action name even while QuickButton
        // temporarily displays "Pracuji…" during an asynchronous operation.
        AutomationProperties.SetName(button, "Obnovit výchozí animace");
        AutomationProperties.SetHelpText(button, "Zapne výchozí animace rozhraní. Barevný Glass vzhled se nemění.");
        return button;
    }

    private async Task BuildDeferredSettingsBodyAsync(StackPanel root, int generation)
    {
        if (_settingsDeferredStage == 0)
        {
            if (!await RunLowPrioritySettingsStageAsync("glass-motion", root, generation, () =>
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

            })) return;
            _settingsDeferredStage = 1;
        }

        if (_settingsDeferredStage == 1)
        {
            if (!await RunLowPrioritySettingsStageAsync("safety", root, generation, () =>
            {
                var safety = new StackPanel { Spacing = 8 };
                safety.Children.Add(new TextBlock { Text = CrashLoopGuardService.SafeMode ? "Nouzový režim je aktivní pro tento běh." : "Normální režim. Rizikové subsystémy používají izolované pomocné procesy.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                var safetyActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                safetyActions.Children.Add(QuickButton("Restart do nouzového režimu", () => { SafeModeLauncherService.RestartInSafeMode(); return Task.CompletedTask; }));
                safety.Children.Add(safetyActions);

                // Registry are managed by ONE switch in AI Runtime. Keeping
                // seven more switches here meant two competing places to edit
                // the same consent. NIC settings stay in the Network section.
                safety.Children.Add(new TextBlock
                {
                    Text = "Automatické hlídání výchozích registrů spravuje jeden přepínač v AI Runtime. Případnou ruční opravu (UAC) najdeš tamtéž.",
                    Foreground = TextSecondaryBrush(),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap
                });
                safety.Children.Add(QuickButton("Otevřít AI Runtime", () => ShowSectionAsync("ai-runtime")));
                safety.Children.Add(QuickButton("Síť a Green Ethernet", () => ShowSectionAsync("network")));
                root.Children.Add(BuildSectionSurface("settings", "Stabilita a obnova", "Nouzový režim a ochrana proti problémům při startu", safety));
            })) return;
            _settingsDeferredStage = 2;
        }

        // Backup / Restore already has an always-visible hero shortcut and its
        // own navigation page. Avoid a duplicate settings card and dispatcher
        // round-trip after retiring the old theme picker.
        if (_settingsDeferredStage == 2)
        {
            if (!await RunLowPrioritySettingsStageAsync("tail", root, generation, () =>
            {
                root.Children.Add(ActionCard("Aplikace po spuštění", "Otevře systémovou správu aplikací po spuštění.", "Otevřít", () => { ProcessRunner.Open("ms-settings:startupapps"); return Task.CompletedTask; }));

            })) return;
            _settingsDeferredStage = 3;
        }
    }

    private Task<bool> RunLowPrioritySettingsStageAsync(string stage, StackPanel root, int generation, Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != _navigationGeneration ||
                _section != "settings" ||
                !ReferenceEquals(root, _settingsDeferredBody))
            {
                tcs.TrySetResult(false);
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                action();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                LogService.Error("settings", $"Deferred settings stage failed: {stage}", ex);
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);
        return tcs.Task;
    }
}
