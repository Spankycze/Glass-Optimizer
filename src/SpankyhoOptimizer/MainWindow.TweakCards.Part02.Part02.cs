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
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void SyncAttachedClassicCacheRevisionStamp(string sectionKey, string cacheKey)
    {
        long stamp = CurrentTweakRevisionStamp();
        if (sectionKey == "network" && _networkPageCache != null)
        {
            _networkPageRevisionStamp = stamp;
            return;
        }

    }

    private void RefreshClassicTweakCard(Border item)
    {
        RefreshClassicTweakCardPhase(item);
    }

    private void RefreshCards(bool force = false)
    {
        if (_virtualTweakRows != null)
            RefreshVirtualTweakRows(force);
        RefreshVirtualSectionDashboardMetrics(_section);

        foreach (Border item in ContentStack.Children.OfType<Border>())
            RefreshClassicTweakCard(item);
        // Detached cached pages are not visible, and touching their WinUI
        // controls makes every System/Privacy toggle also refresh unrelated
        // NIC, GPU and storage cards. Those sections refresh on cache attach
        // via RefreshCardsIfTweakRevisionChanged.
        if (_section == "network" && _networkTweakHost is { } networkHost &&
            ContentStack.Children.Contains(networkHost))
        {
            foreach (Border item in networkHost.Children.OfType<Border>())
                RefreshClassicTweakCard(item);
        }
        if (_section == "gpu" && _gpuTweakHost is { } gpuHost &&
            ContentStack.Children.Contains(gpuHost))
        {
            foreach (Border item in gpuHost.Children.OfType<Border>())
                RefreshClassicTweakCard(item);
        }
        if (_section == "storage" && _storageTweakHost is { } storageHost &&
            ContentStack.Children.Contains(storageHost))
        {
            foreach (Border item in storageHost.Children.OfType<Border>())
                RefreshClassicTweakCard(item);
        }
    }

    private void UpdateDirtyState()
    {
        int num = _tweaks.Count((TweakDefinition x) => x.IsDirty);
        if (num <= 0)
        {
            if (_actionBarInitialized && ActionBar.Visibility != Visibility.Collapsed)
            {
                ActionBar.Visibility = Visibility.Collapsed;
                UpdateRowlessShellGeometry();
            }
            return;
        }

        EnsureActionBarInitialized();
        // Most toggle edits leave the action bar visible. Recalculating the
        // entire WinUI shell geometry on every row change causes unnecessary
        // layout work; only a true visibility transition needs that update.
        if (ActionBar.Visibility != Visibility.Visible)
        {
            ActionBar.Visibility = Visibility.Visible;
            UpdateRowlessShellGeometry();
        }
        string countText = num == 1
            ? "1 nevyřízená změna" : $"{num} nevyřízených změn";
        if (!string.Equals(DirtyText.Text, countText, StringComparison.Ordinal))
            DirtyText.Text = countText;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) =>
        SafeTaskService.Forget(ApplyClickCoreAsync(), "tweaks", "Apply selected tweaks");

    private async Task<bool> ReconcileCancelledApplyAsync(IEnumerable<TweakDefinition> requested, string area)
    {
        var immediateReadBack = requested.Where(x => !x.RestartRequired).Distinct().ToArray();
        if (immediateReadBack.Length == 0) return true;

        using var reconcileCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            // A cancelled batch needs factual Windows readback, not an
            // implicit "Discard". Preserve any user-selected target still
            // pending after the engine's best-effort rollback.
            await _engine.DetectAsync(immediateReadBack, reconcileCts.Token);
            bool verified = immediateReadBack.All(x => x.IsLoaded);
            if (verified)
                LogService.Info("tweaks",
                    $"CANCEL_RECONCILE_OK area={area} count={immediateReadBack.Length}");
            else
                LogService.Info("tweaks",
                    $"CANCEL_RECONCILE_INCOMPLETE area={area} count={immediateReadBack.Length}");
            return verified;
        }
        catch (OperationCanceledException)
        {
            LogService.Info("tweaks", $"CANCEL_RECONCILE_TIMEOUT area={area} count={immediateReadBack.Length}");
            return false;
        }
        catch (Exception ex)
        {
            LogService.Error("tweaks", $"Cancelled apply reconcile failed area={area}", ex);
            return false;
        }
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        // Do not reset Pending while a confirmed batch is being applied or
        // post-apply native readback is reconciling those same definitions.
        if (Volatile.Read(ref _tweakApplyInProgress) != 0) return;
        foreach (TweakDefinition tweak in _tweaks)
        {
            tweak.Pending = tweak.Current;
        }
        RefreshCards(force: true);
        QueueDirtyStateRefresh();
    }
}
