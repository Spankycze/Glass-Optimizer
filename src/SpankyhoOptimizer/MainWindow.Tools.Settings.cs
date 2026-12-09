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

    private List<UIElement>? _settingsPageCache;

    private DateTime _settingsPageCacheAt;

    private StackPanel? _settingsDeferredBody;

    private bool _settingsDeferredQueued;

    private bool _settingsDeferredRunning;

    private int _settingsDeferredStage;

    private void BuildSettingsPage()
    {
        if (_settingsPageCache != null)
        {
            _settingsPageCacheAt = DateTime.UtcNow;
            foreach (var element in _settingsPageCache) AttachCachedElement(element);
            if (_settingsDeferredBody != null && _settingsDeferredStage < 3) ScheduleDeferredSettingsBody();
            return;
        }

        var phase = System.Diagnostics.Stopwatch.StartNew();
        var heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heroActions.Children.Add(QuickButton("Záloha / Obnova", async () => await ShowSectionAsync("restore")));
        ContentStack.Children.Add(BuildSectionHero("settings", "Application", "Nastavení", $"Windows {Environment.OSVersion.Version.Build}", heroActions));
        long heroMs = phase.ElapsedMilliseconds;

        var appState = new StackPanel { Spacing = 5 };
        appState.Children.Add(new TextBlock { Text = $"VERZE {RuntimeVersionInfo.PublicVersion(typeof(MainWindow).Assembly)}   •   REŽIM {(CrashLoopGuardService.SafeMode ? "SAFE MODE" : "NORMAL")}   •   VZHLED DARK GLASS", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap });
        appState.Children.Add(new TextBlock { Text = "Záloha a obnova jsou dostupné přímo z Nastavení.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        ContentStack.Children.Add(BuildSectionSurface("settings", "Stav aplikace", "Rychlý přehled konfigurace", appState));
        long stateMs = phase.ElapsedMilliseconds - heroMs;

        _settingsDeferredBody = new StackPanel { Spacing = 10 };
        ContentStack.Children.Add(_settingsDeferredBody);
        _settingsDeferredStage = 0;
        _settingsPageCache = SnapshotChildren(ContentStack);
        _settingsPageCacheAt = DateTime.UtcNow;
        ScheduleDeferredSettingsBody();
    }

    private void ScheduleDeferredSettingsBody()
    {
        StackPanel? host = _settingsDeferredBody;
        if (_settingsDeferredQueued || _settingsDeferredRunning || host == null || _settingsDeferredStage >= 3) return;
        int generation = _navigationGeneration;
        _settingsDeferredQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _settingsDeferredQueued = false;
            if (generation != _navigationGeneration ||
                _section != "settings" ||
                !ReferenceEquals(_settingsDeferredBody, host) ||
                _settingsDeferredStage >= 3)
                return;
            _settingsDeferredRunning = true;
            SafeTaskService.Forget(
                RunDeferredSettingsBodyOnceAsync(host, generation),
                "settings",
                "Deferred settings UI");
        }))
        {
            // Dispatcher rejection is possible during window disposal. Do not
            // leave settings permanently marked queued after enqueue failure.
            _settingsDeferredQueued = false;
        }
    }

    private async Task RunDeferredSettingsBodyOnceAsync(StackPanel host, int generation)
    {
        try
        {
            await BuildDeferredSettingsBodyAsync(host, generation);
        }
        finally
        {
            // An older navigation task must never clear the state of a newly
            // created settings host. Reattach may require resuming the remaining
            // stages when navigation changed while the old job was in flight.
            if (ReferenceEquals(_settingsDeferredBody, host))
            {
                _settingsDeferredRunning = false;
                if (generation != _navigationGeneration && _section == "settings" &&
                    _settingsDeferredStage < 3)
                    ScheduleDeferredSettingsBody();
            }
        }
    }

    private void InvalidateSettingsPageCache()
    {
        _settingsPageCache = null;
        _settingsDeferredBody = null;
        _settingsDeferredQueued = false;
        _settingsDeferredRunning = false;
        _settingsDeferredStage = 0;
        _settingsPageCacheAt = default;
    }
}
