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

    private void BuildDebloatDialogLayoutPhase(DebloatDialogState state, StackPanel actions)
    {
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
