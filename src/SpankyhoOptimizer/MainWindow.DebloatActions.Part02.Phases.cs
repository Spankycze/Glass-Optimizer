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

    private sealed class DebloatDialogState
    {
        internal IReadOnlyList<InstalledAppInfo> Apps { get; init; } = Array.Empty<InstalledAppInfo>();
        internal bool SmokeOnly { get; init; }
        internal int OperationGeneration { get; set; }
        internal Dictionary<string, bool> Keep { get; set; } = null!;
        internal Dictionary<string, bool> Selected { get; set; } = null!;
        internal Dictionary<string, ListViewItem> CachedRows { get; set; } = null!;
        internal Dictionary<string, CheckBox> CachedChecks { get; set; } = null!;
        internal bool SyncingSelection { get; set; }
        internal ComboBox Category { get; set; } = null!;
        internal ComboBox Risk { get; set; } = null!;
        internal ComboBox Scope { get; set; } = null!;
        internal TextBox Search { get; set; } = null!;
        internal string Query { get; set; } = string.Empty;
        internal TextBlock Count { get; set; } = null!;
        internal ListView ListHost { get; set; } = null!;
        internal List<InstalledAppInfo> Filtered { get; set; } = new();
        internal StackPanel Root { get; set; } = null!;
    }

    private void BuildDebloatDialogControls(DebloatDialogState state)
    {
        state.OperationGeneration = _navigationGeneration;
        // The manual dialog must honor the SAME persisted Keep exceptions as
        // the Recommended removal flow. Explicit user checkboxes may override.
        state.Keep = _debloatKeep;
        state.Selected = state.Apps.ToDictionary(x => x.PackageFullName,
            x => IsRecommendedDebloatSelection(x, state.Keep), StringComparer.OrdinalIgnoreCase);
        // Dialog-scoped controls survive category/risk filter changes.
        // Avoid rebuilding hundreds of cards and re-registering logo loaders
        // whenever the user changes a filter or selects a preset.
        state.CachedRows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
        state.CachedChecks = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        state.SyncingSelection = false;
        state.Category = new ComboBox { MinWidth = 150 };
        foreach (var v in new[] { "Všechny kategorie", "Microsoft Extras", "Média", "Gaming", "Komunikace", "Nástroje", "Third-party", "Systém" }) state.Category.Items.Add(v);
        state.Category.SelectedIndex = 0;
        state.Risk = new ComboBox { MinWidth = 130 };
        foreach (var v in new[] { "Všechna rizika", "Bezpečné", "Volitelné", "Pokročilé", "Chráněné" }) state.Risk.Items.Add(v);
        state.Risk.SelectedIndex = 0;
        state.Scope = new ComboBox { MinWidth = 150, ItemsSource = new[] { "Aktuální uživatel", "Všichni uživatelé" }, SelectedIndex = 0 };
        state.Search = new TextBox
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
        state.Query = string.Empty;
        state.Count = new TextBlock { Foreground = TextSecondaryBrush(), FontSize = 12.5 };
        state.ListHost = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MaxHeight = 520,
            ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")
        };
        state.Filtered = state.Apps.ToList();
    }

    private bool DebloatCategoryMatches(DebloatDialogState state, InstalledAppInfo a) => state.Category.SelectedIndex switch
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
    private bool DebloatRiskMatches(DebloatDialogState state, InstalledAppInfo a) => state.Risk.SelectedIndex switch
    {
        1 => a.Risk == DebloatRisk.Safe,
        2 => a.Risk == DebloatRisk.Optional,
        3 => a.Risk == DebloatRisk.Advanced,
        4 => a.Protected || a.Risk == DebloatRisk.Protected,
        _ => true
    };

    private bool DebloatQueryMatches(DebloatDialogState state, InstalledAppInfo a) =>
        DebloatSearch.Contains(a.DisplayName, state.Query) ||
        DebloatSearch.Contains(a.Publisher, state.Query) ||
        DebloatSearch.Contains(a.Reason, state.Query);

    private void DebloatRenderList(DebloatDialogState state)
    {
            // Keep one ListViewItem per package for the entire dialog lifetime.
            // Filtering only collapses existing items: clearing/re-adding live
            // WinUI children can reparent visuals and repeatedly trigger Loaded.
            state.Filtered = state.Apps.Where(a => DebloatCategoryMatches(state, a) && DebloatRiskMatches(state, a) && DebloatQueryMatches(state, a)).ToList();
            var visible = new HashSet<string>(
                state.Filtered.Select(app => app.PackageFullName), StringComparer.OrdinalIgnoreCase);
            foreach (var app in state.Filtered)
            {
                string package = app.PackageFullName;
                if (state.CachedRows.ContainsKey(package)) continue;
                var cb = new CheckBox
                {
                    IsChecked = state.Selected[package],
                    IsEnabled = IsDebloatSelectable(app),
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = app
                };
                cb.Checked += (_, _) =>
                {
                    if (state.SyncingSelection) return;
                    state.Selected[package] = true;
                    DebloatUpdateCount(state);
                };
                cb.Unchecked += (_, _) =>
                {
                    if (state.SyncingSelection) return;
                    state.Selected[package] = false;
                    DebloatUpdateCount(state);
                };
                state.CachedChecks[package] = cb;
                var row = new ListViewItem
                {
                    Content = BuildInstalledAppRow(app, cb),
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                state.CachedRows[package] = row;
                state.ListHost.Items.Add(row);
            }
            foreach (var pair in state.CachedRows)
                pair.Value.Visibility = visible.Contains(pair.Key)
                    ? Visibility.Visible : Visibility.Collapsed;
            DebloatUpdateCount(state);
    }

    private void DebloatApplySelection(DebloatDialogState state, Func<InstalledAppInfo, bool> choose)
    {
            foreach (var app in state.Apps)
                // Bulk presets respect persisted Keep exceptions. Only an
                // explicit checkbox click can opt an excluded package back in.
                state.Selected[app.PackageFullName] = IsDebloatSelectable(app) &&
                    !(state.Keep.TryGetValue(app.PackageFullName, out bool keepSaved) && keepSaved) &&
                    choose(app);
            state.SyncingSelection = true;
            try
            {
                // Presets never need to rebuild the visible list.
                foreach (var entry in state.CachedChecks)
                    entry.Value.IsChecked = state.Selected[entry.Key];
            }
            finally { state.SyncingSelection = false; }
            DebloatUpdateCount(state);
    }

    private void DebloatUpdateCount(DebloatDialogState state)
    {
            int n = state.Selected.Count(x => x.Value);
            int exclusions = state.Apps.Count(a => state.Keep.TryGetValue(a.PackageFullName, out bool saved) && saved);
            state.Count.Text = $"Zobrazeno: {state.Filtered.Count}/{state.Apps.Count}  •  Vybráno: {n}  •  Ponechat: {exclusions}";
    }

    private void DebloatApplyQuery(DebloatDialogState state, string? value) { state.Query = DebloatSearch.Normalize(value); DebloatRenderList(state); }

    private void BuildDebloatDialogLayout(DebloatDialogState state, CancellationToken token)
    {
        state.Root = new StackPanel { Spacing = 10 };
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        filters.Children.Add(state.Category); filters.Children.Add(state.Risk); filters.Children.Add(state.Scope); filters.Children.Add(state.Search);
        state.Root.Children.Add(filters); state.Root.Children.Add(state.Count);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Doporučené", () =>
        {
            DebloatApplySelection(state, app => IsRecommendedDebloatSelection(app, state.Keep));
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Bezpečné", () =>
        {
            DebloatApplySelection(state, app => app.Risk == DebloatRisk.Safe);
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Vybrat filtrované", () =>
        {
            var visible = new HashSet<string>(
                state.Filtered.Select(app => app.PackageFullName), StringComparer.OrdinalIgnoreCase);
            DebloatApplySelection(state, app => state.Selected[app.PackageFullName] || visible.Contains(app.PackageFullName));
            return Task.CompletedTask;
        }));
        actions.Children.Add(QuickButton("Zrušit vše", () =>
        {
            DebloatApplySelection(state, _ => false);
            return Task.CompletedTask;
        }));
        state.Root.Children.Add(actions);
        state.Root.Children.Add(state.ListHost);
        DebloatRenderList(state);
    }
}

