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

    private bool DebloatMatches(DebloatPageState state, DebloatRowViewModel row)
    {
            if (state.FilterMode == 0 && !row.Source.Recommended) return false;
            if (state.FilterMode == 2 && !row.Remove) return false;
            return DebloatSearch.Contains(row.DisplayName, state.Query) ||
                   DebloatSearch.Contains(row.Source.Publisher, state.Query) ||
                   DebloatSearch.Contains(row.Source.Reason, state.Query);
    }

    private int DebloatCountSelected(DebloatPageState state)
    {
            int count = 0;
            for (int i = 0; i < state.Source.Length; i++)
                if (state.Source[i].Remove && IsDebloatSelectable(state.Source[i].Source))
                    count++;
            return count;
    }

    private void DebloatUpdateFilterButtons(DebloatPageState state, int selected)
    {
            state.FilterButtons[0].Content = $"Doporučené  {state.RecommendedCount}";
            state.FilterButtons[1].Content = $"Vše  {state.Source.Length}";
            state.FilterButtons[2].Content = $"Vybrané  {selected}";
            for (int i = 0; i < state.FilterButtons.Length; i++)
            {
                bool on = i == state.FilterMode;
                state.FilterButtons[i].Background = on ? AccentSoftBrush() : SectionCardBackgroundBrush();
                state.FilterButtons[i].BorderBrush = on ? AccentBrush() : SectionBorderBrush();
                state.FilterButtons[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                state.FilterButtons[i].Opacity = on ? 1 : .82;
            }
    }

    private void DebloatUpdateCount(DebloatPageState state, int? visibleCount = null, int? selectedCount = null)
    {
            int visible = visibleCount ?? state.Source.Count(row => DebloatMatches(state, row));
            int selected = selectedCount ?? DebloatCountSelected(state);
            state.Summary.Text = selected == 0 ? "Zatím nic nevybráno" : $"Vybráno {selected} aplikací";
            state.CountText.Text = $"Zobrazeno {visible} z {state.Source.Length} • vybráno {selected}";
            state.RemoveButton.IsEnabled = selected > 0;
    }

    private void DebloatRefreshList(DebloatPageState state)
    {
            var filtered = state.Source.Where(row => DebloatMatches(state, row)).ToArray();
            state.Repeater.ItemsSource = filtered;
            DebloatUpdateCount(state, filtered.Length);
    }

    private Button DebloatMakeFilterButton(DebloatPageState state, int mode)
    {
            var button = new Button { MinHeight = 34 };
            ApplyPillButtonAppearance(button);
            button.Padding = new Thickness(12, 5, 12, 5);
            button.Click += (_, _) =>
            {
                state.FilterMode = mode;
                DebloatRefreshList(state);
            };
            state.FilterButtons[mode] = button;
            return button;
    }

    private void WireDebloatFilters(DebloatPageState state)
    {
        state.RecommendedCount = state.Source.Count(x => x.Source.Recommended);
        state.FilterStrip.Children.Add(DebloatMakeFilterButton(state, 0));
        state.FilterStrip.Children.Add(DebloatMakeFilterButton(state, 1));
        state.FilterStrip.Children.Add(DebloatMakeFilterButton(state, 2));
        state.Search.TextChanged += (_, _) =>
        {
            state.Query = DebloatSearch.Normalize(state.Search.Text);
            DebloatRefreshList(state);
        };
    }
}

