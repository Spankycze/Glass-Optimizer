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
    private void ScheduleDefenderActions(bool tamper, CancellationToken token)
    {
        StackPanel? host = _defenderActionsHost;
        if (_defenderActionsQueued || host == null || host.Children.Count > 0) return;
        int generation = _navigationGeneration;
        _defenderActionsQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _defenderActionsQueued = false;
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "defender" ||
                !ReferenceEquals(_defenderActionsHost, host) ||
                host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (tamper)
                host.Children.Add(ActionCard("Tamper Protection je zapnutý", "Windows blokuje část změn Defenderu. Otevři Windows Security a vypni Tamper Protection ručně, pokud to systém dovolí.", "Otevřít Windows Security", () => { ProcessRunner.Open("windowsdefender://threatsettings"); return Task.CompletedTask; }));
            host.Children.Add(ActionCard("Vypnout Defender AV", "Vytvoří bod obnovení a použije podporované policy/service/task změny. Tamper Protection může část změn odmítnout.", "Vypnout", RunDefenderDisableAsync));
            host.Children.Add(ActionCard("Obnovit Defender", "Vrátí policy, služby a naplánované úlohy Defenderu.", "Obnovit", RunDefenderRestoreAsync));
            LogService.Info("performance", $"DEFENDER_ACTIONS_DEFERRED ms={sw.ElapsedMilliseconds} tamper={tamper}");
        })) _defenderActionsQueued = false;
    }

    internal async Task RunDefenderDeferredActionsSmokeAsync()
    {
        InvalidateDefenderPageCache(includeStaticShell: true);
        await ShowSectionAsync("defender");
        bool tamper = WindowsActions.IsTamperProtectionOn();
        int expectedActions = tamper ? 3 : 2;
        int expectedModules = _tweaks.Count;
        for (int i = 0; i < 40 &&
             ((_defenderActionsHost?.Children.Count ?? 0) < expectedActions ||
              (_defenderModulesHost?.Children.Count ?? 0) < expectedModules ||
              _defenderModulesCard == null ||
              _defenderActionsCard == null); i++)
            await Task.Delay(25);

        int actualActions = _defenderActionsHost?.Children.Count ?? 0;
        int actualModules = _defenderModulesHost?.Children.Count ?? 0;
        if (actualActions < expectedActions)
            throw new InvalidOperationException($"Deferred Defender actions incomplete: expected={expectedActions} actual={actualActions}.");
        if (actualModules < expectedModules)
            throw new InvalidOperationException($"Deferred Defender modules incomplete: expected={expectedModules} actual={actualModules}.");
        if (_defenderStatusRows.Count != DefenderStatusModules.Length ||
            _defenderStatusRows.Values.Any(x => string.IsNullOrWhiteSpace(x.Text)))
            throw new InvalidOperationException("Defender protection status rows are incomplete.");
        AssertDefenderAdvancedCard(_defenderModulesCard, "modules");
        AssertDefenderAdvancedCard(_defenderActionsCard, "actions");
        LogService.Info("performance",
            $"DEFENDER_DEFERRED_ACTIONS_SMOKE_OK actions={actualActions} modules={actualModules} statusRows={_defenderStatusRows.Count}");
    }

    private static void AssertDefenderAdvancedCard(Border? card, string name)
    {
        if (card?.Child is not Expander expander)
            throw new InvalidOperationException($"Defender advanced {name} expander is missing.");
        if (expander.IsExpanded)
            throw new InvalidOperationException($"Defender advanced {name} expander must start collapsed.");
    }

    private async Task DetectDefenderAndRefreshAsync(
        Models.TweakDefinition[] tweaks,
        int generation,
        CancellationToken token)
    {
        try
        {
            await _engine.DetectFreshAsync(tweaks, TimeSpan.FromSeconds(20), token);
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "defender") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "defender") return;
                RefreshCards();
                UpdateDefenderStaticStatus();
                if (_defenderPageCache != null)
                    _defenderPageRevisionStamp = CurrentTweakRevisionStamp();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Background Defender detect failed", ex);
            if (token.IsCancellationRequested || generation != _navigationGeneration) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "defender") return;
                ShowActionFeedback(
                    "Defender — ověření stavu",
                    ActionFeedbackKind.Failed,
                    "Nepodařilo se načíst skutečný stav Defenderu: " + ex.Message);
            });
        }
    }

    private async Task RunDefenderDisableAsync()
    {
        if (WindowsActions.IsTamperProtectionOn())
        {
            // The warning card already explains the block; do not open a modal.
            ShowActionFeedback(
                "Defender AV",
                ActionFeedbackKind.Unsupported,
                "Tamper Protection je zapnutý. Optimizer ho neobchází; změny proveď přes Windows Security.");
            return;
        }
        if (!await ShowStyledConfirmAsync("Vypnout Defender AV?", "Sníží se ochrana proti malwaru. Firewall zůstane beze změny. Pokračovat?", "Vypnout", "Zrušit", "Advanced Defender")) return;
        try
        {
            if (!await WindowsActions.EnsureRecentRestorePointAsync("Spankyho Optimizer - Before Defender changes"))
            {
                ShowActionFeedback(
                    "Defender AV",
                    ActionFeedbackKind.Failed,
                    "Bod obnovení se nepodařilo vytvořit, takže se Defender nemění.");
                return;
            }

            await WindowsActions.MaxDisableDefenderAsync();
            var verify = CatalogService.GetDefenderTweaks().Where(x => x.Id != "def.firewall").ToList();
            await _engine.DetectAsync(verify);
            int confirmed = verify.Count(x => x.IsLoaded && x.Current);
            int unknown = verify.Count(x => !x.IsLoaded);
            string resultText = $"Ověření dokončeno: {confirmed}/{verify.Count} požadovaných změn je potvrzených. Nezjištěno: {unknown}.";
            ShowActionFeedback(
                "Defender AV",
                confirmed == verify.Count && unknown == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                resultText);
        }
        catch (Exception ex)
        {
            LogService.Error("Defender disable failed", ex);
            ShowActionFeedback("Defender AV", ActionFeedbackKind.Failed, "Vypnutí Defenderu selhalo: " + ex.Message);
        }
        finally
        {
            await RefreshDefenderPageAsync();
        }
    }

    private async Task RunDefenderRestoreAsync()
    {
        try
        {
            await WindowsActions.RestoreDefenderAsync();
            var verify = CatalogService.GetDefenderTweaks();
            await _engine.DetectAsync(verify);
            int remaining = verify.Count(x => x.IsLoaded && x.Current);
            int unknown = verify.Count(x => !x.IsLoaded);
            string resultText = remaining == 0 && unknown == 0
                ? "Nastavení Defenderu bylo vráceno a ověřeno."
                : $"Obnova proběhla, ale aktivních zůstává {remaining} položek a nezjištěných je {unknown}.";
            ShowActionFeedback(
                "Defender — obnova",
                remaining == 0 && unknown == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                resultText);
        }
        catch (Exception ex)
        {
            LogService.Error("Defender restore failed", ex);
            ShowActionFeedback("Defender — obnova", ActionFeedbackKind.Failed, "Obnova Defenderu selhala: " + ex.Message);
        }
        finally
        {
            await RefreshDefenderPageAsync();
        }
    }

    private async Task RefreshDefenderPageAsync()
    {
        InvalidateDefenderPageCache(includeStaticShell: true);
        if (_section == "defender")
            await ShowSectionAsync("defender");
    }
}
