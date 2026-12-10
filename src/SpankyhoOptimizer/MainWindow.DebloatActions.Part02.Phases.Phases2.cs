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

    private void DebloatRenderListPhase(DebloatDialogState state)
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
}

