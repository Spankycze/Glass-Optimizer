using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void RunDebloatSmokeSelections(IReadOnlyList<InstalledAppInfo> apps, Dictionary<string, bool> selected, Dictionary<string, ListViewItem> cachedRows, Dictionary<string, CheckBox> cachedChecks, ComboBox category, ComboBox risk, TextBox search, TextBlock count, ListView listHost, List<InstalledAppInfo> filtered, Action<Func<InstalledAppInfo, bool>> applySelection, Action<string?> applyQuery)
    {
        if (cachedRows.Count != apps.Count || listHost.Items.Count != apps.Count)
            throw new InvalidOperationException("Debloat dialog failed initial row creation.");
        var originals = cachedRows.ToDictionary(x => x.Key, x => x.Value,
            StringComparer.OrdinalIgnoreCase);
        for (int option = 1; option <= 4; option++)
        {
            risk.SelectedIndex = option;
            int visible = cachedRows.Count(x => x.Value.Visibility == Visibility.Visible);
            if (visible != 1 || cachedRows.Count != apps.Count ||
                originals.Any(x => !ReferenceEquals(x.Value, cachedRows[x.Key])))
                throw new InvalidOperationException(
                    $"Debloat risk filter did not reuse its rows, option={option} visible={visible}.");
        }
        risk.SelectedIndex = 0;
        category.SelectedIndex = 6; // Third-party
        if (cachedRows.Count(x => x.Value.Visibility == Visibility.Visible) != 2)
            throw new InvalidOperationException("Debloat category filter produced incorrect visible rows.");
        applySelection(a => a.Risk == DebloatRisk.Safe);
        if (!selected[apps[0].PackageFullName] ||
            selected.Where(x => x.Key != apps[0].PackageFullName).Any(x => x.Value) ||
            cachedChecks.Any(x => x.Value.IsChecked != selected[x.Key]))
            throw new InvalidOperationException("Debloat selection preset became inconsistent.");
        // Combining category and risk filters must not reparent any card,
        // and a filtered additive selection must retain hidden choices.
        risk.SelectedIndex = 2; // Optional
        if (cachedRows.Count(x => x.Value.Visibility == Visibility.Visible) != 1)
            throw new InvalidOperationException("Debloat combined filters selected the wrong apps.");
        applySelection(app => selected[app.PackageFullName] ||
            filtered.Any(visible => visible.PackageFullName == app.PackageFullName));
        if (!selected[apps[0].PackageFullName] || !selected[apps[1].PackageFullName] ||
            selected[apps[2].PackageFullName] || selected[apps[3].PackageFullName])
            throw new InvalidOperationException("Debloat filtered selection lost hidden safe selection.");
        // No preset, including select-all, is allowed to enable protected packages.
        category.SelectedIndex = 0;
        risk.SelectedIndex = 4; // Protected
        if (cachedRows.Count(x => x.Value.Visibility == Visibility.Visible) != 1)
            throw new InvalidOperationException("Protected risk filter is not stable.");
        applySelection(_ => true);
        if (selected[apps[3].PackageFullName] ||
            cachedChecks[apps[3].PackageFullName].IsEnabled ||
            cachedChecks[apps[3].PackageFullName].IsChecked != false ||
            !count.Text.Contains("Vybráno: 3", StringComparison.Ordinal))
            throw new InvalidOperationException("Protected app was selected by a preset.");
        applySelection(_ => false);
        if (selected.Values.Any(value => value) ||
            cachedChecks.Any(entry => entry.Value.IsChecked != false))
            throw new InvalidOperationException("Debloat clear-all did not clear every checkbox.");
        risk.SelectedIndex = 0;
        if (cachedRows.Values.Any(row => row.Visibility != Visibility.Visible) ||
            listHost.Items.Count != apps.Count ||
            originals.Any(entry => !ReferenceEquals(entry.Value, cachedRows[entry.Key])))
            throw new InvalidOperationException("Debloat filters did not restore stable original rows.");
        applyQuery("optional");
        if (cachedRows.Count(x => x.Value.Visibility == Visibility.Visible) != 1 ||
            cachedRows[apps[1].PackageFullName].Visibility != Visibility.Visible)
            throw new InvalidOperationException("Debloat search filter did not narrow visible rows.");
        applyQuery("   ");
        if (cachedRows.Values.Any(row => row.Visibility != Visibility.Visible))
            throw new InvalidOperationException("Clearing the debloat search did not restore every row.");
        applyQuery("bezpecna");
        if (cachedRows.Count(x => x.Value.Visibility == Visibility.Visible) != 1 ||
            cachedRows[apps[0].PackageFullName].Visibility != Visibility.Visible)
            throw new InvalidOperationException("Debloat search is not diacritics-insensitive.");
        applyQuery(null);
        if (!string.Equals(count.Text.Split('•')[0].Trim(), "Zobrazeno: 4/4", StringComparison.Ordinal))
            throw new InvalidOperationException($"Debloat search count is wrong: {count.Text}");
        LogService.Info("debloat",
            $"DEBLOAT_DIALOG_FILTER_SMOKE_OK rows={apps.Count} risk=4 category=true combined=true additive=true protected=true clearAll=true reused=true search=true folding=true");
        return;
    }

    private async Task ConfirmAndRunDebloatAsync(IReadOnlyList<InstalledAppInfo> apps, CancellationToken token, int operationGeneration, Dictionary<string, bool> selected, ComboBox scope)
    {
        var chosen = apps.Where(a => selected.TryGetValue(a.PackageFullName, out bool yes) &&
            yes && IsDebloatSelectable(a)).ToArray();
        if (chosen.Length == 0) return;
        bool removeAllUsers = scope.SelectedIndex == 1;
        if (removeAllUsers && !await ShowStyledConfirmAsync(
            "Odebrat aplikace všem uživatelům?",
            $"Vybráno {chosen.Length} balíčků. Tento zásah ovlivní také ostatní účty Windows. " +
            "Standardně se odebírá pouze aktuálnímu uživateli.",
            "Potvrdit všem uživatelům", "Zrušit", "Rozsah odebrání: všechny účty")) return;
        if (chosen.Any(x => x.Risk == DebloatRisk.Advanced) && !await ShowStyledConfirmAsync("Advanced Appx balíky", "Výběr obsahuje Microsoft balíky mimo Recommended. Ty mohou být navázané na další funkce Windows.", "Pokračovat", "Zrušit", "Debloater V3")) return;
        string preview = string.Join("\n", chosen.Take(24).Select(x => "• " + x.DisplayName));
        if (!await ShowStyledConfirmAsync(
            $"Odebrat {chosen.Length} aplikací ({(removeAllUsers ? "všichni uživatelé" : "aktuální uživatel")})?",
            preview + "\n\nOdeberou se jen vybrané Appx balíčky. Žádné další zásahy do registru.",
            "Spustit", "Zrušit", "Před změnou se vytvoří Restore Point")) return;
        if (token.IsCancellationRequested || operationGeneration != _navigationGeneration ||
            _section != "debloat") return;
        if (!await WindowsActions.EnsureRecentRestorePointAsync("Spankyho Optimizer - Before Debloater V3"))
        {
            ShowActionFeedback("Debloater", ActionFeedbackKind.Failed,
                "Bod obnovení nebyl vytvořen. Žádné aplikace nebyly odebrány.");
            await ShowStyledInfoAsync("Debloater — odebrání zastaveno",
                "Windows nepotvrdil vytvoření bodu obnovení. Odebrání aplikací bylo bezpečně zrušeno.");
            return;
        }
        if (token.IsCancellationRequested || operationGeneration != _navigationGeneration ||
            _section != "debloat") return;
        var outcome = await RunDebloatProgressAsync(chosen, token, allUsers: removeAllUsers);
        if ((outcome.RefreshCompleted || outcome.ReloadRequested) && !token.IsCancellationRequested &&
            operationGeneration == _navigationGeneration && _section == "debloat")
            await ShowSectionAsync("debloat");
    }
}

