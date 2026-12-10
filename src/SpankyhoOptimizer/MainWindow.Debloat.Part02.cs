using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task BuildDebloatPageAsync(CancellationToken token)
    {
        _debloatActionToken = token;
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var root = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        // Prefer the lightweight summary snapshot for first paint. Persistent logo-map
        // hydration performs disk I/O and File.Exists checks and belongs in the deferred enrichment path.
        var apps = InstalledAppService.TryGetMemorySnapshot(includeLogos: false);
        long snapshotMs = perf.ElapsedMilliseconds;
        if (apps == null)
        {
            Microsoft.UI.Xaml.FrameworkElement loadingHero;
            if (_prewarmedDebloatLoadingHero != null &&
                _prewarmedDebloatThemePreference == _themePreference)
            {
                loadingHero = _prewarmedDebloatLoadingHero;
                _prewarmedDebloatLoadingHero = null;
                _prewarmedDebloatThemePreference = null;
            }
            else
            {
                loadingHero = BuildModernSectionHero(
                    "debloat",
                    "Debloater",
                    "Bezpečný správce aplikací s doporučeným výběrem, seznamem ponechaných aplikací a chráněnými balíky.",
                    "ČIŠTĚNÍ APLIKACÍ",
                    "Načítám nainstalované aplikace…");
            }

            root.Children.Add(loadingHero);
            ContentStack.Children.Add(root);
            int coldGeneration = _navigationGeneration;
            SafeTaskService.Forget(LoadDebloatAfterFirstFrameAsync(token, coldGeneration), "debloat", "Load installed apps");
            return;
        }

        token.ThrowIfCancellationRequested();
        var source = GetDebloatRows(apps);
        foreach (var vm in source)
            _debloatKeep[vm.Source.PackageFullName] = vm.Keep;
        long rowsMs = perf.ElapsedMilliseconds - snapshotMs;

        var repeater = new ItemsRepeater
        {
            ItemTemplate = DebloatRowTemplate(),
            Layout = new StackLayout { Spacing = 0 },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var list = new ScrollViewer
        {
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = repeater
        };

        int filterMode = 0;
        string query = string.Empty;
        var filterButtons = new Button[3];
        var filterStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var countText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        var search = new TextBox
        {
            PlaceholderText = "Hledat aplikaci…",
            MinWidth = 210,
            MaxWidth = 260,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 4, 12, 4),
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush()
        };
        search.HorizontalAlignment = HorizontalAlignment.Right;
        var removeButton = PrimaryQuickButton("Odebrat vybrané", () => RemoveSelectedDebloatAsync(source, token));
        removeButton.MinWidth = 170;
        var summary = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };

        bool Matches(DebloatRowViewModel row)
        {
            if (filterMode == 0 && !row.Source.Recommended) return false;
            if (filterMode == 2 && !row.Remove) return false;
            return DebloatSearch.Contains(row.DisplayName, query) ||
                   DebloatSearch.Contains(row.Source.Publisher, query) ||
                   DebloatSearch.Contains(row.Source.Reason, query);
        }

        int recommendedCount = source.Count(x => x.Source.Recommended);

        int CountSelected()
        {
            int count = 0;
            for (int i = 0; i < source.Length; i++)
                if (source[i].Remove && IsDebloatSelectable(source[i].Source))
                    count++;
            return count;
        }

        void UpdateFilterButtons(int selected)
        {
            filterButtons[0].Content = $"Doporučené  {recommendedCount}";
            filterButtons[1].Content = $"Vše  {source.Length}";
            filterButtons[2].Content = $"Vybrané  {selected}";
            for (int i = 0; i < filterButtons.Length; i++)
            {
                bool on = i == filterMode;
                filterButtons[i].Background = on ? AccentSoftBrush() : SectionCardBackgroundBrush();
                filterButtons[i].BorderBrush = on ? AccentBrush() : SectionBorderBrush();
                filterButtons[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                filterButtons[i].Opacity = on ? 1 : .82;
            }
        }

        void UpdateCount(int? visibleCount = null, int? selectedCount = null)
        {
            int visible = visibleCount ?? source.Count(Matches);
            int selected = selectedCount ?? CountSelected();
            summary.Text = selected == 0 ? "Zatím nic nevybráno" : $"Vybráno {selected} aplikací";
            countText.Text = $"Zobrazeno {visible} z {source.Length} • vybráno {selected}";
            removeButton.IsEnabled = selected > 0;
            UpdateFilterButtons(selected);
        }

        void RefreshList()
        {
            var filtered = source.Where(Matches).ToArray();
            repeater.ItemsSource = filtered;
            UpdateCount(filtered.Length);
        }

        Button MakeFilterButton(int mode)
        {
            var button = new Button { MinHeight = 34 };
            ApplyPillButtonAppearance(button);
            button.Padding = new Thickness(12, 5, 12, 5);
            button.Click += (_, _) =>
            {
                filterMode = mode;
                RefreshList();
            };
            filterButtons[mode] = button;
            return button;
        }

        filterStrip.Children.Add(MakeFilterButton(0));
        filterStrip.Children.Add(MakeFilterButton(1));
        filterStrip.Children.Add(MakeFilterButton(2));
        search.TextChanged += (_, _) =>
        {
            query = DebloatSearch.Normalize(search.Text);
            RefreshList();
        };

        var filterBar = new Grid { ColumnSpacing = 10 };
        filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterBar.Children.Add(filterStrip);
        Grid.SetColumn(search, 1);
        filterBar.Children.Add(search);

        var summaryHint = new TextBlock
        {
            Text = "Před odebráním se vytvoří bod obnovení.",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        var summaryStack = new StackPanel { Spacing = 2 };
        summaryStack.Children.Add(summary);
        summaryStack.Children.Add(summaryHint);
        var footerGrid = new Grid { ColumnSpacing = 12 };
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.Children.Add(summaryStack);
        Grid.SetColumn(removeButton, 1);
        removeButton.VerticalAlignment = VerticalAlignment.Center;
        footerGrid.Children.Add(removeButton);
        var footer = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Child = footerGrid
        };

        _debloatSelectionChanged = () => UpdateCount();
        int recommended = recommendedCount;
        int protectedCount = apps.Count(x => x.Protected);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Obnovit", () =>
        {
            InstalledAppService.InvalidateCache();
            InvalidateDebloatPageCache();
            return ShowSectionAsync("debloat");
        }));
        root.Children.Add(BuildModernSectionHero(
            "debloat",
            "Debloater",
            "Zaškrtni, co chceš odebrat. Doporučené položky jsou předvybrané a nic se neodebere bez potvrzení.",
            "APLIKACE K ODEBRÁNÍ",
            $"{apps.Count} aplikací • {recommended} doporučených • {protectedCount} chráněných",
            actions));

        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(filterBar);
        body.Children.Add(countText);
        body.Children.Add(list);
        body.Children.Add(footer);
        root.Children.Add(BuildSectionSurface(
            "debloat",
            "Aplikace k odebrání",
            "Zaškrtnuté položky se odeberou až po potvrzení a vytvoření bodu obnovení.",
            body));
        RefreshList();
        long listMs = perf.ElapsedMilliseconds - snapshotMs - rowsMs;
        ContentStack.Children.Add(root);
        long totalMs = perf.ElapsedMilliseconds;
        long composeMs = totalMs - snapshotMs - rowsMs - listMs;
        if (totalMs >= 15)
            LogService.Info("performance", $"DEBLOAT_UI_PHASE snapshotMs={snapshotMs} rowsMs={rowsMs} listMs={listMs} composeMs={composeMs} totalMs={totalMs} apps={apps.Count}");

        if (InstalledAppService.SummaryNeedsBackgroundRefresh)
        {
            SafeTaskService.Forget(
                RefreshDebloatDetailsAfterIdleAsync(source, apps, token, _navigationGeneration),
                "debloat",
                "Refresh persisted installed-app snapshot + logos");
        }
        else
        {
            SafeTaskService.Forget(
                EnrichDebloatLogosAsync(source, token),
                "debloat",
                "Deferred installed-app logo enrichment");
        }
    }
}
