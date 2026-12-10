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

    private async Task RemoveSelectedDebloatAsyncPhase2(CancellationToken token, int operationGeneration, InstalledAppInfo[] chosen)
    {
        try { await SaveDebloatKeepStoreAsync(); }
        catch (Exception ex)
        {
            LogService.Error("debloat", "Debloat selection save failed", ex);
            ShowActionFeedback("Debloater", ActionFeedbackKind.Failed, ex.Message);
            await ShowStyledInfoAsync("Debloater — odebrání zastaveno", "Výběr se nepodařilo bezpečně uložit. Odebrání aplikací bylo zrušeno.");
            return;
        }
        if (token.IsCancellationRequested || operationGeneration != _navigationGeneration ||
            _section != "debloat") return;
        if (chosen.Any(x => x.Risk == DebloatRisk.Advanced) &&
            !await ShowStyledConfirmAsync("Pokročilé balíky",
                "Výběr obsahuje Microsoft balíky mimo doporučené. Mohou být navázané na další funkce Windows.",
                "Pokračovat", "Zrušit", "Debloater")) return;
        // The removal scope is an explicit choice, not a hidden default: an
        // all-users removal leaves no local staging package behind, so only the
        // Store can bring such an app back.
        var scopePicker = new ComboBox
        {
            MinWidth = 220,
            ItemsSource = new[] { "Aktuální uživatel", "Všichni uživatelé" },
            SelectedIndex = 0
        };
        var scopeRoot = new StackPanel { Spacing = 8 };
        await RemoveSelectedDebloatAsyncPhase(token, operationGeneration, chosen, scopePicker, scopeRoot);
    }
}
