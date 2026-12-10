using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task ShowPluginManagerAsyncPhase(CancellationToken token)
    {
        try
        {
        var plugins = SpankyExtensionService.LoadPlugins();
        if (plugins.Count == 0)
        {
            System.IO.Directory.CreateDirectory(SpankyExtensionService.PluginRoot);
            await ShowStyledInfoAsync("Spanky Plugins", "Ve složce Plugins zatím není žádný JSON manifest. Systém spouští pouze vestavěná tweak ID, ne cizí skripty.");
            ProcessRunner.Open(SpankyExtensionService.PluginRoot); return;
        }
        var combo = new ComboBox { MinWidth = 420, ItemsSource = plugins.Select(x => x.Name).ToArray(), SelectedIndex = 0 };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = TextSecondaryBrush() };
        void RefreshInfo()
        {
            int i = Math.Max(0, combo.SelectedIndex);
            var p = plugins[i];
            info.Text = $"{p.Description}\nAutor: {p.Author} • verze {p.Version} • build {p.MinBuild}-{p.MaxBuild}\nTweaky: {p.Tweaks.Length}";
        }
        combo.SelectionChanged += (_, _) => RefreshInfo(); RefreshInfo();
        var root = new StackPanel { Spacing = 10, Children = { combo, info } };
        if (!await ShowStyledContentAsync("Spanky Plugins", "Plugin je bezpečný manifest, který skládá pouze existující tweak ID Optimizeru.", root, "Použít plugin")) return;
        var plugin = plugins[Math.Max(0, combo.SelectedIndex)];
        int build = Environment.OSVersion.Version.Build;
        if (build < plugin.MinBuild || build > plugin.MaxBuild) { await ShowStyledInfoAsync("Plugin není kompatibilní", $"Build {build} není v rozsahu {plugin.MinBuild}-{plugin.MaxBuild}."); return; }
        var all = GetAllExtensionTweaks().ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var selected = plugin.Tweaks.Where(all.ContainsKey).Select(id => all[id]).ToArray();
        if (selected.Length == 0) { await ShowStyledInfoAsync("Spanky Plugins", "Manifest neobsahuje žádná známá tweak ID."); return; }
        await _engine.DetectAsync(selected, token);
        // Stage the desired ON state without changing shared catalog definitions before confirmation.
        var dirty = selected.Where(x => x.IsLoaded && !x.Current).ToArray();
        if (dirty.Length == 0) { await ShowStyledInfoAsync("Spanky Plugins", "Všechny položky pluginu už jsou aktivní."); return; }
        if (!await ShowStyledConfirmAsync($"Použít plugin {plugin.Name}?", string.Join(Environment.NewLine, dirty.Take(24).Select(x => "• " + x.Name)), "Použít", "Zrušit", $"{dirty.Length} změn")) return;
        await WarnIfRollbackUnavailableAsync("Spankyho Optimizer - Before plugin changes", plugin.Name);
        token.ThrowIfCancellationRequested();
        foreach (var tweak in dirty) tweak.Pending = true;
        var progressResult = await RunCancellableWithProgressAsync(
            plugin.Name,
            $"Aplikuji {dirty.Length} změn…",
            async progressToken =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, progressToken);
                return await _engine.ApplyAsync(dirty, linked.Token);
            },
            result => result.Count == 0,
            result => result.Count == 0 ? string.Empty : string.Join(" • ", result.Take(2)));
        if (!progressResult.Completed)
        {
            LogService.Info("extensions", $"Plugin apply cancelled: {plugin.Name}");
            bool verified = await ReconcileCancelledApplyAsync(dirty, "extensions:plugin:" + plugin.Name);
            RefreshCards(force: true);
            QueueDirtyStateRefresh();
            if (!verified && !token.IsCancellationRequested)
                ShowActionFeedback(plugin.Name, ActionFeedbackKind.Failed,
                    "Operace byla přerušena; stav změněných funkcí nebylo možné ověřit.");
            return;
        }
        var errors = progressResult.Result;
        if (errors.Count > 0) await ShowMessageAsync(plugin.Name, string.Join(Environment.NewLine, errors.Take(10)));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            LogService.Info("extensions", "Spanky Plugins cancelled by navigation.");
        }
    }
}

