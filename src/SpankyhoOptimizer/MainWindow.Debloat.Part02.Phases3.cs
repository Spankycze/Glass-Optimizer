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

    private void BuildDebloatLayoutPhase(DebloatPageState state)
    {
        var filterBar = new Grid { ColumnSpacing = 10 };
        filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterBar.Children.Add(state.FilterStrip);
        Grid.SetColumn(state.Search, 1);
        filterBar.Children.Add(state.Search);

        var summaryHint = new TextBlock
        {
            Text = "Před odebráním se vytvoří bod obnovení.",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        var summaryStack = new StackPanel { Spacing = 2 };
        summaryStack.Children.Add(state.Summary);
        summaryStack.Children.Add(summaryHint);
        var footerGrid = new Grid { ColumnSpacing = 12 };
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.Children.Add(summaryStack);
        Grid.SetColumn(state.RemoveButton, 1);
        state.RemoveButton.VerticalAlignment = VerticalAlignment.Center;
        footerGrid.Children.Add(state.RemoveButton);
        var footer = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Child = footerGrid
        };

        _debloatSelectionChanged = () => DebloatUpdateCount(state);
        int recommended = state.RecommendedCount;
        int protectedCount = state.Apps.Count(x => x.Protected);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(QuickButton("Obnovit", () =>
        {
            InstalledAppService.InvalidateCache();
            InvalidateDebloatPageCache();
            return ShowSectionAsync("debloat");
        }));
        state.Root.Children.Add(BuildModernSectionHero(
            "debloat",
            "Debloater",
            "Zaškrtni, co chceš odebrat. Doporučené položky jsou předvybrané a nic se neodebere bez potvrzení.",
            "APLIKACE K ODEBRÁNÍ",
            $"{state.Apps.Count} aplikací • {recommended} doporučených • {protectedCount} chráněných",
            actions));

        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(filterBar);
        body.Children.Add(state.CountText);
        body.Children.Add(state.List);
        body.Children.Add(footer);
        state.Root.Children.Add(BuildSectionSurface(
            "debloat",
            "Aplikace k odebrání",
            "Zaškrtnuté položky se odeberou až po potvrzení a vytvoření bodu obnovení.",
            body));
        DebloatRefreshList(state);
        long listMs = state.Perf.ElapsedMilliseconds - state.SnapshotMs - state.RowsMs;
        ContentStack.Children.Add(state.Root);
        long totalMs = state.Perf.ElapsedMilliseconds;
        long composeMs = totalMs - state.SnapshotMs - state.RowsMs - listMs;
        if (totalMs >= 15)
            LogService.Info("performance", $"DEBLOAT_UI_PHASE state.SnapshotMs={state.SnapshotMs} state.RowsMs={state.RowsMs} listMs={listMs} composeMs={composeMs} totalMs={totalMs} state.Apps={state.Apps.Count}");

        if (InstalledAppService.SummaryNeedsBackgroundRefresh)
        {
            SafeTaskService.Forget(
                RefreshDebloatDetailsAfterIdleAsync(state.Source, state.Apps, state.Token, _navigationGeneration),
                "debloat",
                "Refresh persisted installed-app snapshot + logos");
        }
    }
}

