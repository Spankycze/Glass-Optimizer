using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void AddNicAdvancedCapabilityCard(StackPanel host, IReadOnlyDictionary<string, string> caps,
        string title, string description, string[] aliases, bool? recommendedOn = null, bool allowAbTest = false)
    {
        string current = CapabilityValue(caps, title);
        if (string.Equals(current, "Unsupported", StringComparison.OrdinalIgnoreCase))
        {
            LogService.Info("network", $"NIC capability hidden-unsupported={title}");
            return;
        }

        string cardAdapterName = caps.TryGetValue("Adapter", out string? adapterName)
            ? adapterName ?? string.Empty : string.Empty;
        bool hasAdapterIdentity = !string.IsNullOrWhiteSpace(cardAdapterName);
        bool? isOn = NicCapabilityIsOn(current);

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var textStack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush() });
        string recommendation = recommendedOn.HasValue
            ? $"Recommended: {(recommendedOn.Value ? "ON" : "OFF")}."
            : allowAbTest ? "Doporučené: TEST / A/B." : "Recommended: driver default.";
        var detail = new TextBlock
        {
            Text = $"Aktuální: {current} • {recommendation} Důvod: {description}",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        textStack.Children.Add(detail);
        row.Children.Add(textStack);

        var stateText = new TextBlock
        {
            Text = isOn.HasValue ? (isOn.Value ? "ON" : "OFF") : "Neznámý",
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            Foreground = isOn == true ? SuccessBrush() : TextSecondaryBrush()
        };
        var switchTrack = new Border
        {
            Width = 44,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = isOn == true ? UnifiedToggleOnTrack() : UnifiedToggleOffTrack(),
            BorderBrush = isOn == true
                ? ThemeColor(158, 116, 207, 250)
                : ThemeColor(96, 130, 171, 209),
            BorderThickness = new Thickness(1)
        };
        var switchKnob = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = ThemeColor(252, 252, 255),
            HorizontalAlignment = isOn == true ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(1)
        };
        var switchVisual = new Grid { Width = 44, Height = 22 };
        switchVisual.Children.Add(switchTrack);
        switchVisual.Children.Add(switchKnob);
        var switchButton = new Button
        {
            Content = switchVisual,
            Padding = new Thickness(0),
            MinWidth = 44,
            MinHeight = 22,
            Width = 44,
            Height = 22,
            Background = null,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        // This Button is a transparent HIT TARGET around a custom 44x22 switch,
        // not an action button. Prevent global blue Button visual-state resources
        // from covering the glass track during hover/press.
        foreach (string state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            switchButton.Resources["ButtonBackground" + state] = ThemeColor(0, 0, 0, 0);
            switchButton.Resources["ButtonBorderBrush" + state] = ThemeColor(0, 0, 0, 0);
        }
        ToolTipService.SetToolTip(switchButton, title);
        EnsureAccessibleButton(switchButton, title);

        bool busy = false;
        bool? currentState = isOn;
        Button? abTestButton = null;

        void UpdateActionAvailability()
        {
            switchButton.IsEnabled = !busy && hasAdapterIdentity && currentState.HasValue;
            if (abTestButton != null) abTestButton.IsEnabled = !busy && hasAdapterIdentity && currentState.HasValue;
        }

        void SetToggleState(bool? value)
        {
            currentState = value;
            switchTrack.Background = value == true ? UnifiedToggleOnTrack() : UnifiedToggleOffTrack();
            switchTrack.BorderBrush = value == true
                ? ThemeColor(158, 116, 207, 250)
                : ThemeColor(96, 130, 171, 209);
            switchKnob.HorizontalAlignment = !value.HasValue ? HorizontalAlignment.Center
                : value.Value ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            stateText.Text = value.HasValue ? (value.Value ? "ON" : "OFF") : "Neznámý";
            stateText.Foreground = value == true ? SuccessBrush() : TextSecondaryBrush();
            UpdateActionAvailability();
        }

        async Task ApplyToggleAsync(bool requested)
        {
            PerformanceProfilesService.NicWorkflowLease? workflow = null;
            try
            {
                switchButton.IsEnabled = false;
                detail.Text = requested ? "Zapínám a ověřuji skutečný stav…" : "Vypínám a ověřuji skutečný stav…";
                LogService.Info("network", $"NIC_TOGGLE_CLICK name={title} requested={requested}");
                workflow = await PerformanceProfilesService.BeginNicWorkflowAsync();
                string result = await workflow.SetToggleAsync(aliases, requested, cardAdapterName);
                PerformanceProfilesService.InvalidateNicCache();

                var freshCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                string freshValue = ReadNicCapabilityForAdapter(freshCaps, title, cardAdapterName);
                bool? actual = NicCapabilityIsOn(freshValue);
                current = freshValue;
                SetToggleState(actual);

                if (!actual.HasValue || actual.Value != requested)
                    throw new InvalidOperationException($"{title}: driver změnu nepotvrdil ({freshValue}).");

                detail.Text = $"Aktuální: {freshValue} • {recommendation} Důvod: {description}";
                ShowActionFeedback(title, ActionFeedbackKind.Verified, result + " • Ověřeno: " + freshValue);
                LogService.Info("network", $"NIC_TOGGLE_VERIFIED name={title} requested={requested} actual={actual} value={freshValue}");
            }
            catch (Exception ex)
            {
                LogService.Error("network", $"Advanced NIC toggle failed: {title}", ex);
                if (workflow == null)
                {
                    // A failed waiter must not invalidate the active owner's snapshot.
                    SetToggleState(null);
                    detail.Text = "Změnu síťové karty se nepodařilo zahájit: " + ex.Message;
                    ShowActionFeedback(title, ActionFeedbackKind.Failed, detail.Text);
                    return;
                }
                PerformanceProfilesService.InvalidateNicCache();
                try
                {
                    var freshCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                    string freshValue = ReadNicCapabilityForAdapter(freshCaps, title, cardAdapterName);
                    current = freshValue;
                    SetToggleState(NicCapabilityIsOn(freshValue));
                    detail.Text = $"Aktuální: {freshValue} • změna se nepodařila: {ex.Message}";
                }
                catch
                {
                    SetToggleState(null);
                    detail.Text = "Stav síťové karty nelze ověřit. Změna se nepodařila: " + ex.Message;
                }
                ShowActionFeedback(title, ActionFeedbackKind.Failed, ex.Message);
            }
            finally
            {
                workflow?.Dispose();
                busy = false;
                UpdateActionAvailability();
            }
        }

        switchButton.Click += (_, _) =>
        {
            if (busy || !hasAdapterIdentity || !currentState.HasValue) return;
            bool requested = !currentState.Value;
            busy = true;
            SetToggleState(requested);
            SafeTaskService.Forget(ApplyToggleAsync(requested), "network", "Advanced NIC toggle " + title);
        };

        var rightActions = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        rightActions.Children.Add(switchButton);
        rightActions.Children.Add(stateText);
        if (allowAbTest)
        {
            abTestButton = QuickButton("A/B test", async () =>
            {
                if (busy || !hasAdapterIdentity || !currentState.HasValue) return;
                bool original = currentState.Value;
                string originalValue = current;
                var mutation = new NicAbMutationGuard();
                PerformanceProfilesService.NicWorkflowLease? workflow = null;
                busy = true;
                UpdateActionAvailability();
                try
                {
                    if (!await ShowStyledConfirmAsync(
                        "NIC A/B test",
                        $"{title}\n\nOptimizer změří baseline, přepne pouze tuto vlastnost, restartuje síťový adaptér a změří latency/jitter/loss znovu. Pokud výsledek nebude lepší, původní hodnota se automaticky obnoví.",
                        "Spustit test", "Zrušit", "Síť může na několik sekund vypadnout.")) return;

                    // Own the NIC gate across baseline, trial and recovery, not only
                    // individual writes. Another card/profile must not skew the test.
                    workflow = await PerformanceProfilesService.BeginNicWorkflowAsync();
                    // Capture the exact, fresh driver value after confirmation: an ON
                    // boolean loses Rx-only/Tx-only Flow Control modes during restore.
                    PerformanceProfilesService.InvalidateNicCache();
                    var baselineCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                    originalValue = ReadNicCapabilityForAdapter(baselineCaps, title, cardAdapterName);
                    original = NicCapabilityIsOn(originalValue)
                        ?? throw new InvalidOperationException($"{title}: původní stav ovladače nelze ověřit ({originalValue}).");
                    current = originalValue;
                    SetToggleState(original);
                    detail.Text = "A/B: měřím baseline…";
                    NetworkDiagnosticsService.Invalidate();
                    var baseline = await NetworkDiagnosticsService.MeasureAsync(samples: 10);

                    if (baseline.Received == 0)
                        throw new InvalidOperationException("ICMP baseline nemá odpovědi; A/B test nelze spolehlivě vyhodnotit.");

                    bool trialValue = !original;
                    detail.Text = $"A/B: přepínám na {(trialValue ? "ON" : "OFF")}…";
                    await mutation.ApplyTrialAsync(async () =>
                        { await workflow.SetToggleAsync(aliases, trialValue, cardAdapterName); });
                    PerformanceProfilesService.InvalidateNicCache();
                    NetworkDiagnosticsService.Invalidate();
                    await Task.Delay(800);

                    detail.Text = "A/B: měřím testovací variantu…";
                    var trial = await NetworkDiagnosticsService.MeasureAsync(samples: 10);
                    if (trial.Received == 0)
                        throw new InvalidOperationException("Testovací varianta nemá ICMP odpovědi.");

                    var evaluation = NicAbEvaluationPolicy.Evaluate(baseline, trial);
                    double baselineScore = evaluation.BaselineScore;
                    double trialScore = evaluation.TrialScore;
                    bool improved = evaluation.Improved;

                    if (!improved)
                    {
                        detail.Text = "A/B: test nebyl lepší, obnovuji původní stav…";
                        await mutation.RestoreAsync(async () =>
                            { await workflow!.SetValueAsync(aliases, originalValue, cardAdapterName); });
                        PerformanceProfilesService.InvalidateNicCache();
                    }

                    NetworkDiagnosticsService.Invalidate();
                    var fresh = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                    string freshValue = ReadNicCapabilityForAdapter(fresh, title, cardAdapterName);
                    bool actual = NicCapabilityIsOn(freshValue)
                        ?? throw new InvalidOperationException($"{title}: stav ovladače nelze ověřit ({freshValue}).");
                    if (!improved && !string.Equals(freshValue, originalValue, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"{title}: ovladač nepotvrdil původní hodnotu {originalValue} ({freshValue}).");
                    mutation.ConfirmReadback(actual, expected: improved ? !original : original,
                        restoredOriginal: !improved);
                    current = freshValue;
                    SetToggleState(actual);

                    string result = improved
                        ? $"TEST LEPŠÍ — ponecháno {(actual ? "ON" : "OFF")}. Baseline {baseline.AvgMs:0.0} ms / jitter {baseline.JitterMs:0.0} / loss {baseline.LossPercent:0.0}% → test {trial.AvgMs:0.0} ms / jitter {trial.JitterMs:0.0} / loss {trial.LossPercent:0.0}%."
                        : $"TEST HORŠÍ/STEJNÝ — vráceno na {(actual ? "ON" : "OFF")}. Baseline score {baselineScore:0.0}, test score {trialScore:0.0}.";
                    detail.Text = result;
                    ShowActionFeedback(title + " A/B", ActionFeedbackKind.Verified, result);
                    LogService.Info("network", $"NIC_AB_TEST name={title} original={original} keptTrial={improved} baselineScore={baselineScore:0.00} trialScore={trialScore:0.00}");
                }
                catch (Exception ex)
                {
                    if (workflow == null)
                    {
                        SetToggleState(null);
                        detail.Text = "A/B test se nepodařilo zahájit: " + ex.Message;
                        ShowActionFeedback(title + " A/B", ActionFeedbackKind.Failed, detail.Text);
                        return;
                    }
                    Exception? rollbackError = null;
                    if (mutation.MayHaveChanged)
                    {
                        try
                        {
                            await mutation.RestoreAsync(async () =>
                                { await workflow!.SetValueAsync(aliases, originalValue, cardAdapterName); });
                        }
                        catch (Exception restoreEx)
                        {
                            rollbackError = restoreEx;
                            LogService.Error("network", "NIC A/B rollback failed: " + title, restoreEx);
                        }
                    }

                    PerformanceProfilesService.InvalidateNicCache();
                    NetworkDiagnosticsService.Invalidate();
                    string readbackResult;
                    try
                    {
                        var verifiedCaps = await PerformanceProfilesService.GetNicCapabilitiesAsync();
                        string verifiedValue = ReadNicCapabilityForAdapter(verifiedCaps, title, cardAdapterName);
                        bool verifiedOn = NicCapabilityIsOn(verifiedValue)
                            ?? throw new InvalidOperationException("Stav ovladače nelze ověřit.");
                        current = verifiedValue;
                        SetToggleState(verifiedOn);
                        if (string.Equals(verifiedValue, originalValue, StringComparison.OrdinalIgnoreCase))
                        {
                            mutation.ConfirmReadback(verifiedOn, original, restoredOriginal: true);
                            readbackResult = "Původní stav ověřen.";
                        }
                        else
                            readbackResult = "VAROVÁNÍ: původní stav síťové karty nebyl obnoven.";
                    }
                    catch (Exception readbackEx)
                    {
                        LogService.Error("network", "NIC A/B recovery read-back failed: " + title, readbackEx);
                        SetToggleState(null);
                        readbackResult = "VAROVÁNÍ: stav síťové karty nelze ověřit.";
                    }
                    if (rollbackError != null)
                        readbackResult += " Obnovení ovladače selhalo: " + rollbackError.Message;
                    detail.Text = "A/B test selhal: " + ex.Message + " " + readbackResult;
                    ShowActionFeedback(title + " A/B", ActionFeedbackKind.Failed, detail.Text);
                }
                finally
                {
                    workflow?.Dispose();
                    busy = false;
                    UpdateActionAvailability();
                }
            });
            rightActions.Children.Add(abTestButton);
        }
        SetToggleState(isOn);

        Grid.SetColumn(rightActions, 1);
        row.Children.Add(rightActions);

        host.Children.Add(new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.15 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = row
        });
    }


    // NIC property mutations may succeed at driver level and then throw during
    // verification. Mark the attempt *before* awaiting, and retain that state
    // until the original setting has been confirmed by an independent read.
    private sealed class NicAbMutationGuard
    {
        internal bool MayHaveChanged { get; private set; }

        internal async Task ApplyTrialAsync(Func<Task> apply)
        {
            MayHaveChanged = true;
            await apply();
        }

        internal async Task RestoreAsync(Func<Task> restore)
        {
            if (MayHaveChanged)
                await restore();
        }

        internal void ConfirmReadback(bool actual, bool expected, bool restoredOriginal)
        {
            if (actual != expected)
                throw new InvalidOperationException(
                    "NIC A/B read-back did not confirm the expected driver setting.");
            if (restoredOriginal)
                MayHaveChanged = false;
        }
    }


}
