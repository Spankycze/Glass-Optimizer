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
    private async Task ShowInstalledDebloatDialogAsync(
        IReadOnlyList<InstalledAppInfo> apps, CancellationToken token, bool smokeOnly = false)
    {
        int operationGeneration = _navigationGeneration;
        // The manual dialog must honor the SAME persisted Keep exceptions as
        // the Recommended removal flow. Explicit user checkboxes may override.
        var keep = _debloatKeep;
        var selected = apps.ToDictionary(x => x.PackageFullName,
            x => IsRecommendedDebloatSelection(x, keep), StringComparer.OrdinalIgnoreCase);
        // Dialog-scoped controls survive category/risk filter changes.
        // Avoid rebuilding hundreds of cards and re-registering logo loaders
        // whenever the user changes a filter or selects a preset.
        var cachedRows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
        var cachedChecks = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        bool syncingSelection = false;
        var category = new ComboBox { MinWidth = 150 };
        foreach (var v in new[] { "Všechny kategorie", "Microsoft Extras", "Média", "Gaming", "Komunikace", "Nástroje", "Third-party", "Systém" }) category.Items.Add(v);
        category.SelectedIndex = 0;
        var risk = new ComboBox { MinWidth = 130 };
        foreach (var v in new[] { "Všechna rizika", "Bezpečné", "Volitelné", "Pokročilé", "Chráněné" }) risk.Items.Add(v);
        risk.SelectedIndex = 0;
        var scope = new ComboBox { MinWidth = 150, ItemsSource = new[] { "Aktuální uživatel", "Všichni uživatelé" }, SelectedIndex = 0 };
        var search = new TextBox
        {
            PlaceholderText = "Hledat aplikaci, vydavatele…",
            MinWidth = 190,
            MaxWidth = 240,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 2, 10, 2),
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush()
        };
        string query = string.Empty;
        var count = new TextBlock { Foreground = TextSecondaryBrush(), FontSize = 12.5 };
        var listHost = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MaxHeight = 520,
            ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")
        };
        List<InstalledAppInfo> filtered = apps.ToList();

        bool CategoryMatches(InstalledAppInfo a) => category.SelectedIndex switch
        {
            1 => a.Category == DebloatCategory.MicrosoftExtras,
            2 => a.Category == DebloatCategory.Media,
            3 => a.Category == DebloatCategory.Gaming,
            4 => a.Category == DebloatCategory.Communication,
            5 => a.Category == DebloatCategory.Tools,
            6 => a.Category == DebloatCategory.ThirdParty,
            7 => a.Category == DebloatCategory.System,
            _ => true
        };
        // The visible labels are Czech, while InstalledAppInfo.RiskLabel
        // is English (Safe/Optional/Advanced/Protected). Compare the enum,
        // not translated presentation strings.
        bool RiskMatches(InstalledAppInfo a) => risk.SelectedIndex switch
        {
            1 => a.Risk == DebloatRisk.Safe,
            2 => a.Risk == DebloatRisk.Optional,
            3 => a.Risk == DebloatRisk.Advanced,
            4 => a.Protected || a.Risk == DebloatRisk.Protected,
            _ => true
        };
        bool QueryMatches(InstalledAppInfo a) =>
            DebloatSearch.Contains(a.DisplayName, query) ||
            DebloatSearch.Contains(a.Publisher, query) ||
            DebloatSearch.Contains(a.Reason, query);
        void Render()
        {
            // Keep one ListViewItem per package for the entire dialog lifetime.
            // Filtering only collapses existing items: clearing/re-adding live
            // WinUI children can reparent visuals and repeatedly trigger Loaded.
            filtered = apps.Where(a => CategoryMatches(a) && RiskMatches(a) && QueryMatches(a)).ToList();
            var visible = new HashSet<string>(
                filtered.Select(app => app.PackageFullName), StringComparer.OrdinalIgnoreCase);
            foreach (var app in filtered)
            {
                string package = app.PackageFullName;
                if (cachedRows.ContainsKey(package)) continue;
                var cb = new CheckBox
                {
                    IsChecked = selected[package],
                    IsEnabled = IsDebloatSelectable(app),
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = app
                };
                cb.Checked += (_, _) =>
                {
                    if (syncingSelection) return;
                    selected[package] = true;
                    UpdateCount();
                };
                cb.Unchecked += (_, _) =>
                {
                    if (syncingSelection) return;
                    selected[package] = false;
                    UpdateCount();
                };
                cachedChecks[package] = cb;
                var row = new ListViewItem
                {
                    Content = BuildInstalledAppRow(app, cb),
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                cachedRows[package] = row;
                listHost.Items.Add(row);
            }
            foreach (var pair in cachedRows)
                pair.Value.Visibility = visible.Contains(pair.Key)
                    ? Visibility.Visible : Visibility.Collapsed;
            UpdateCount();
        }

        void ApplySelection(Func<InstalledAppInfo, bool> choose)
        {
            foreach (var app in apps)
                // Bulk presets respect persisted Keep exceptions. Only an
                // explicit checkbox click can opt an excluded package back in.
                selected[app.PackageFullName] = IsDebloatSelectable(app) &&
                    !(keep.TryGetValue(app.PackageFullName, out bool keepSaved) && keepSaved) &&
                    choose(app);
            syncingSelection = true;
            try
            {
                // Presets never need to rebuild the visible list.
                foreach (var entry in cachedChecks)
                    entry.Value.IsChecked = selected[entry.Key];
            }
            finally { syncingSelection = false; }
            UpdateCount();
        }

        void UpdateCount()
        {
            int n = selected.Count(x => x.Value);
            int exclusions = apps.Count(a => keep.TryGetValue(a.PackageFullName, out bool saved) && saved);
            count.Text = $"Zobrazeno: {filtered.Count}/{apps.Count}  •  Vybráno: {n}  •  Ponechat: {exclusions}";
        }
        category.SelectionChanged += (_, _) => Render();
        risk.SelectionChanged += (_, _) => Render();
        void ApplyQuery(string? value) { query = DebloatSearch.Normalize(value); Render(); }
        search.TextChanged += (_, _) => ApplyQuery(search.Text);

        var root = new StackPanel { Spacing = 10 };
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        filters.Children.Add(category); filters.Children.Add(risk); filters.Children.Add(scope); filters.Children.Add(search);
        root.Children.Add(filters); root.Children.Add(count);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Doporučené", () =>
        {
            ApplySelection(app => IsRecommendedDebloatSelection(app, keep));
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Bezpečné", () =>
        {
            ApplySelection(app => app.Risk == DebloatRisk.Safe);
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Vybrat filtrované", () =>
        {
            var visible = new HashSet<string>(
                filtered.Select(app => app.PackageFullName), StringComparer.OrdinalIgnoreCase);
            ApplySelection(app => selected[app.PackageFullName] || visible.Contains(app.PackageFullName));
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Zrušit vše", () =>
        {
            ApplySelection(_ => false);
            return Task.CompletedTask;
        }));
        root.Children.Add(actions);
        root.Children.Add(listHost);
        Render();

        if (smokeOnly) RunDebloatSmokeSelections(apps, selected, cachedRows, cachedChecks, category, risk, search, count, listHost, filtered, ApplySelection, ApplyQuery);


        if (!await ShowStyledContentAsync("Debloater",
            "Chráněné aplikace nejdou vybrat. Uložené výjimky Ponechat respektují všechny hromadné předvolby; pouze ruční výběr je může změnit. Pokročilé položky vyžadují další potvrzení.",
            root, "Pokračovat")) return;
        await ConfirmAndRunDebloatAsync(apps, token, operationGeneration, selected, scope);
    }
}
