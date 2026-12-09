using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void SchedulePowerRecommendedCards(CancellationToken token)
    {
        int generation = _navigationGeneration;
        if ((_powerRecommendedQueued && _powerRecommendedQueuedGeneration == generation) ||
            _powerRecommendedHost == null ||
            _powerRecommendedSettings == null ||
            _powerRecommendedRendered >= _powerRecommendedSettings.Length)
            return;

        // An abandoned callback from another page visit must not block new work.
        _powerRecommendedQueued = true;
        _powerRecommendedQueuedGeneration = generation;
        QueuePowerRecommendedBatch(token, generation);
    }

    private void QueuePowerRecommendedBatch(CancellationToken token, int generation)
    {
        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "power" ||
                _powerRecommendedHost == null ||
                _powerRecommendedSettings == null ||
                _powerRecommendedQueuedGeneration != generation)
            {
                // Do not clear the pending state of a newer visit.
                if (_powerRecommendedQueuedGeneration == generation)
                    _powerRecommendedQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int start = _powerRecommendedRendered;
            // Cards take ~1–3 ms per three on the measured warm path.
            // Four per turn reduce dispatcher/layout churn without creating
            // all twelve controls during the first navigation frame.
            int end = Math.Min(start + 4, _powerRecommendedSettings.Length);
            for (int i = start; i < end; i++)
            {
                var card = PowerSettingCard(_powerRecommendedSettings[i]);
                card.HorizontalAlignment = HorizontalAlignment.Stretch;
                _powerRecommendedHost.Children.Add(card);
            }
            _powerRecommendedRendered = end;

            if (end < _powerRecommendedSettings.Length)
                QueuePowerRecommendedBatch(token, generation);
            else
                _powerRecommendedQueued = false;
        });
        if (!queued && _powerRecommendedQueuedGeneration == generation)
            _powerRecommendedQueued = false;
    }

    private void SchedulePowerAdvancedCards(CancellationToken token)
    {
        int generation = _navigationGeneration;
        if ((_powerAdvancedQueued && _powerAdvancedQueuedGeneration == generation) ||
            _powerAdvancedHost == null ||
            _powerAdvancedSettings == null ||
            _powerAdvancedRendered >= _powerAdvancedSettings.Length)
            return;

        _powerAdvancedQueued = true;
        _powerAdvancedQueuedGeneration = generation;
        QueuePowerAdvancedBatch(token, generation);
    }

    private void QueuePowerAdvancedBatch(CancellationToken token, int generation)
    {
        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "power" ||
                _powerAdvancedHost == null ||
                _powerAdvancedSettings == null ||
                _powerAdvancedQueuedGeneration != generation)
            {
                if (_powerAdvancedQueuedGeneration == generation)
                    _powerAdvancedQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int start = _powerAdvancedRendered;
            // Two advanced cards per turn reduce five dispatcher hops to
            // three, retaining the deferred first frame and ordering.
            int end = Math.Min(start + 2, _powerAdvancedSettings.Length);
            for (int i = start; i < end; i++)
            {
                var card = PowerSettingCard(_powerAdvancedSettings[i]);
                card.HorizontalAlignment = HorizontalAlignment.Stretch;
                _powerAdvancedHost.Children.Add(card);
            }
            _powerAdvancedRendered = end;

            if (end < _powerAdvancedSettings.Length)
                QueuePowerAdvancedBatch(token, generation);
            else
                _powerAdvancedQueued = false;
        });
        if (!queued && _powerAdvancedQueuedGeneration == generation)
            _powerAdvancedQueued = false;
    }

    private UIElement PowerSettingsGrid(PowerSettingState[] settings)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        long previousMs = 0;
        long firstCardMs = 0;
        long maxCardMs = 0;
        string maxCardId = string.Empty;
        var stack = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int i = 0; i < settings.Length; i++)
        {
            var setting = settings[i];
            var card = PowerSettingCard(setting);
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            stack.Children.Add(card);
            long now = perf.ElapsedMilliseconds;
            long cardMs = now - previousMs;
            previousMs = now;
            if (i == 0) firstCardMs = cardMs;
            if (cardMs > maxCardMs) { maxCardMs = cardMs; maxCardId = setting.Id; }
        }
        if (perf.ElapsedMilliseconds >= 8)
            LogService.Info("performance", $"POWER_GRID_PHASE count={settings.Length} firstCardMs={firstCardMs} maxCardMs={maxCardMs} maxCardId={maxCardId} totalMs={perf.ElapsedMilliseconds}");
        return stack;
    }

    private Border PowerSettingCard(PowerSettingState state)
    {
        var root = new StackPanel { Spacing = 8 };
        var top = new Grid { ColumnSpacing = 10 };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(new TextBlock
        {
            Text = state.Title,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        var badge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 3, 7, 3),
            Background = state.IsApplied ? SuccessBrush() : WarningBrush(),
            VerticalAlignment = VerticalAlignment.Top
        };
        badge.Child = new TextBlock
        {
            Text = state.CurrentValue is null ? "NEDOSTUPNÉ" : state.IsApplied ? "AKTIVNÍ" : "NEAKTIVNÍ",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = OnAccentTextBrush()
        };
        Grid.SetColumn(badge, 1);
        top.Children.Add(badge);
        root.Children.Add(top);

        root.Children.Add(new TextBlock
        {
            Text = state.Description,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var current = PowerValueBlock("AKTUÁLNĚ", state.CurrentText);
        current.Width = 210;
        var target = PowerValueBlock("RECOMMENDED", state.RecommendedText);
        target.Width = 210;
        values.Children.Add(current);
        values.Children.Add(target);
        root.Children.Add(values);

        var apply = new Button
        {
            Content = state.IsApplied ? "Ověřeno" : "Nastavit cílovou hodnotu",
            IsEnabled = !state.IsApplied && state.CurrentValue is not null,
            Padding = new Thickness(12, 5, 12, 5),
            CornerRadius = new CornerRadius(6),
            Background = state.IsApplied ? SurfaceBrush() : AccentBrush(),
            Foreground = TextPrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        ApplyMaterialButtonAppearance(apply, primary: !state.IsApplied);
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        apply.Click += (_, _) => SafeTaskService.Forget(
            ApplyPowerSettingAsync(), "power", "Apply setting " + state.Id);
        async Task ApplyPowerSettingAsync()
        {
            try
            {
                apply.IsEnabled = false;
                await WindowsActions.SetCurrentPowerOptionAsync(state.Subgroup, state.Setting, state.RecommendedValue);
                InvalidatePowerPageCache();
                PowerPlanStateService.InvalidateCache();
                var refreshed = await PowerPlanStateService.ReadAsync(forceRefresh: true);
                var verified = refreshed.Settings.FirstOrDefault(x => x.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase));
                if (verified?.IsApplied == true)
                    ShowActionFeedback(state.Title, ActionFeedbackKind.Verified, $"Read-back: {verified.CurrentText}.");
                else
                    ShowActionFeedback(state.Title, ActionFeedbackKind.Failed, "Read-back nepotvrdil cílovou hodnotu.");
                await ShowSectionAsync("power");
            }
            catch (Exception ex)
            {
                LogService.Error("Power setting apply failed: " + state.Id, ex);
                await ShowMessageAsync("Power Plan", ex.Message);
                apply.IsEnabled = true;
            }
        }
        root.Children.Add(apply);

        return new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(12, 16, 12, 16),
            Child = root,
            MinHeight = 155
        };
    }
    private StackPanel PowerValueBlock(string label, string value)
    {
        var root = new StackPanel { Spacing = 2 };
        root.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            CharacterSpacing = 90,
            Foreground = TextSecondaryBrush(),
            FontWeight = FontWeights.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 12.5,
            Foreground = TextPrimaryBrush(),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        return root;
    }
}
