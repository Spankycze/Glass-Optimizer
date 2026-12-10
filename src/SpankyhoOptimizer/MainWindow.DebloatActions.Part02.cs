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
        var state = new DebloatDialogState { Apps = apps, SmokeOnly = smokeOnly };
        BuildDebloatDialogControls(state);
        state.Category.SelectionChanged += (_, _) => DebloatRenderList(state);
        state.Risk.SelectionChanged += (_, _) => DebloatRenderList(state);
        state.Search.TextChanged += (_, _) => DebloatApplyQuery(state, state.Search.Text);
        BuildDebloatDialogLayout(state, token);

        if (state.SmokeOnly) RunDebloatSmokeSelections(state.Apps, state.Selected, state.CachedRows, state.CachedChecks, state.Category, state.Risk, state.Search, state.Count, state.ListHost, state.Filtered, app => DebloatApplySelection(state, app), value => DebloatApplyQuery(state, value));


        if (!await ShowStyledContentAsync("Debloater",
            "Chráněné aplikace nejdou vybrat. Uložené výjimky Ponechat respektují všechny hromadné předvolby; pouze ruční výběr je může změnit. Pokročilé položky vyžadují další potvrzení.",
            state.Root, "Pokračovat")) return;
        await ConfirmAndRunDebloatAsync(state.Apps, token, state.OperationGeneration, state.Selected, state.Scope);
    }
}
