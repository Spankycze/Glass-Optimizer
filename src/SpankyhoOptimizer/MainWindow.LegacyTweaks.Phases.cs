using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private bool BuildStorageToolsCachePhase()
    {
        if (_storageMaintenanceCard != null)
        {
            AttachCachedElement(_storageMaintenanceCard);
        return true;
        }
        return false;
    }

    private async Task BuildStorageCleanerActionAsync()
    {
            var scanProgress = await RunCancellableWithProgressAsync(
                "Cleaner — analýza",
                "Počítám velikost bezpečných cache…",
                token => StorageMaintenanceService.ScanSafeCleanupAsync(token));
            if (!scanProgress.Completed)
            {
                LogService.Info("storage", "Cleaner scan cancelled by user.");
                return;
            }
            var scan = scanProgress.Result;
            if (scan.TotalBytes <= 0 || scan.Categories.All(x => x.Bytes <= 0))
            {
                ShowActionFeedback("Cleaner", ActionFeedbackKind.Info, "Bezpečné cache jsou už čisté.");
                await ShowMessageAsync("Cleaner", "Nebyly nalezeny žádné bezpečné cache k vyčištění.");
                return;
            }

            var chooser = new StackPanel { Spacing = 8 };
            chooser.Children.Add(new TextBlock
            {
                Text = $"Celkem nalezeno: {scan.TotalBytes / 1048576d:0.0} MB",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush()
            });

            var checks = new List<CheckBox>(scan.Categories.Count);
            foreach (var category in scan.Categories)
            {
                var check = new CheckBox
                {
                    Content = $"{category.Name} — {category.Bytes / 1048576d:0.0} MB",
                    IsChecked = category.Bytes > 0,
                    IsEnabled = category.Bytes > 0,
                    Tag = category.Id
                };
                checks.Add(check);
                chooser.Children.Add(check);
            }

            var selectionActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            selectionActions.Children.Add(QuickButton("Vybrat vše", () =>
            {
                foreach (CheckBox check in checks)
                    if (check.IsEnabled) check.IsChecked = true;
                return Task.CompletedTask;
            }));
            selectionActions.Children.Add(QuickButton("Zrušit vše", () =>
            {
                foreach (CheckBox check in checks)
                    if (check.IsEnabled) check.IsChecked = false;
                return Task.CompletedTask;
            }));
            chooser.Children.Add(selectionActions);

            if (!await ShowStyledContentAsync(
                    "Cleaner — vyber kategorie",
                    "Nejdřív se velikost skutečně změří. Mažou se pouze bezpečné dočasné a shader cache.",
                    chooser,
                    "Vyčistit vybrané"))
                return;

            var selectedIds = new List<string>(checks.Count);
            foreach (CheckBox check in checks)
                if (check.IsChecked == true && check.Tag is string id)
                    selectedIds.Add(id);
            string[] selected = selectedIds.ToArray();
            if (selected.Length == 0)
            {
                ShowActionFeedback("Cleaner", ActionFeedbackKind.Info, "Není vybraná žádná kategorie.");
                return;
            }

            var clearProgress = await RunCancellableWithProgressAsync(
                "Cleaner",
                "Mažu vybrané cache a ověřuji skutečně uvolněné místo…",
                token => StorageMaintenanceService.ClearSafeCachesAsync(selected, token));
            if (!clearProgress.Completed)
            {
                LogService.Info("storage", "Cleaner delete cancelled by user.");
                return;
            }
            var result = clearProgress.Result;

            var after = await StorageMaintenanceService.ScanSafeCleanupAsync();
            string detail = $"Uvolněno {result.FreedBytes / 1048576d:0.0} MB • zbývá {after.TotalBytes / 1048576d:0.0} MB";
            if (result.FailedFiles > 0) detail += $" • zamčené/nepřístupné soubory: {result.FailedFiles}";
            ShowActionFeedback(
                "Cleaner",
                result.FailedFiles > 0 ? ActionFeedbackKind.Info : ActionFeedbackKind.Verified,
                detail);
            await ShowMessageAsync("Cleaner", detail);
    }
}

