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
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{
    private void ScheduleRenderFirstBackground(string sectionKey, string cacheKey, TweakDefinition[] tweaks, bool staleDetection, CancellationToken token)
    {
        int generation = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != sectionKey) return;

            var immediate = tweaks.Where(x => !x.LazyDetect).ToArray();
            var lazy = tweaks.Where(x => x.LazyDetect).ToArray();

            if (staleDetection && immediate.Length > 0)
                SafeTaskService.Forget(
                    DetectSectionTweaksAndRefreshAsync(sectionKey, cacheKey, immediate, token, generation),
                    "tweaks",
                    "Background immediate detect " + sectionKey);

            if (lazy.Length > 0)
                SafeTaskService.Forget(
                    DetectLazyTweaksAfterSettleAsync(sectionKey, lazy, token, generation),
                    "tweaks",
                    "Background lazy detect " + sectionKey);

            if (sectionKey is "network" or "memory")
                SafeTaskService.Forget(BuildHardwareRecommendedPanelAsync(sectionKey, tweaks, token), sectionKey, "Lazy hardware recommended");
        });
    }

    private object? _sectionDetectGateStore;
    private HashSet<string>? _sectionDetectInFlightStore;
    private object _sectionDetectGate => _sectionDetectGateStore ??= new object();
    private HashSet<string> _sectionDetectInFlight =>
        _sectionDetectInFlightStore ??= new(StringComparer.OrdinalIgnoreCase);

    private async Task DetectSectionTweaksAndRefreshAsync(string sectionKey, string cacheKey, TweakDefinition[] tweaks, CancellationToken token, int generation = -1)
    {
        if (generation < 0) generation = _navigationGeneration;
        lock (_sectionDetectGate)
        {
            if (!_sectionDetectInFlight.Add(cacheKey)) return;
        }
        try
        {
            // Read-only detection is shared work: finish it even when navigation leaves the section,
            // but never outlive the application window.
            await _engine.DetectAsync(tweaks, _windowLifetimeCts.Token);
            _tweakCacheTime[cacheKey] = DateTime.UtcNow;
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != sectionKey) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != sectionKey) return;
                RefreshCards();
                SyncAttachedClassicCacheRevisionStamp(sectionKey, cacheKey);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Background tweak detect failed: " + sectionKey, ex);
            if (!token.IsCancellationRequested &&
                generation == _navigationGeneration &&
                string.Equals(_section, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested ||
                        generation != _navigationGeneration ||
                        !string.Equals(_section, sectionKey, StringComparison.OrdinalIgnoreCase))
                        return;

                    ShowActionFeedback(
                        sectionKey.Equals("privacy", StringComparison.OrdinalIgnoreCase) ? "Privacy & Security" : sectionKey,
                        ActionFeedbackKind.Failed,
                        "Nepodařilo se ověřit skutečný stav některých přepínačů: " + ex.Message);
                });
            }
        }
        finally
        {
            lock (_sectionDetectGate) _sectionDetectInFlight.Remove(cacheKey);
        }
    }
    private async Task DetectLazyTweaksAfterSettleAsync(string sectionKey, TweakDefinition[] tweaks, CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(250, token);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != sectionKey) return;
            await DetectLazyTweaksAsync(sectionKey, tweaks, token);
        }
        catch (OperationCanceledException) { }
    }

    private async Task DetectLazyTweaksAsync(string sectionKey, TweakDefinition[] tweaks, CancellationToken token)
    {
        int generation = _navigationGeneration;
        try
        {
            await _engine.DetectAsync(tweaks, token);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != sectionKey) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == sectionKey)
                    RefreshCards();
            });
        }
        catch (OperationCanceledException) { }
    }


    private sealed record ClassicTweakCardRefs(
        ToggleSwitch Toggle,
        TextBlock ToggleState,
        TextBlock Meta,
        Border StateBadge,
        TextBlock StateText,
        Border VerdictBadge,
        TextBlock VerdictText,
        bool NeutralChrome = false)
    {
        // Counts this card's actual user-toggle writebacks; unlike the global
        // dirty-refresh flag, unrelated tweak detection cannot change it.
        public int UserWritebacks { get; set; }
    }
}
