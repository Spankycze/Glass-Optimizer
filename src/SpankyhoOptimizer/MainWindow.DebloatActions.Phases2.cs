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

    private async Task RemoveSelectedDebloatAsyncPhase(CancellationToken token, int operationGeneration, InstalledAppInfo[] chosen, ComboBox scopePicker, StackPanel scopeRoot)
    {
        scopeRoot.Children.Add(new TextBlock
        {
            Text = "Komu se mají aplikace odebrat?",
            Foreground = TextPrimaryBrush(),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold
        });
        scopeRoot.Children.Add(scopePicker);
        scopeRoot.Children.Add(new TextBlock
        {
            Text = "Odebrání všem uživatelům zasáhne i ostatní účty Windows. " +
                   "Pro takto odebrané aplikace Windows nedrží lokální kopii – " +
                   "vrátit je lze jen přes Microsoft Store.",
            Foreground = TextSecondaryBrush(),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        });
        if (!await ShowStyledContentAsync("Debloater — rozsah odebrání",
            $"Vybráno {chosen.Length} aplikací.", scopeRoot, "Pokračovat")) return;
        bool removeAllUsers = scopePicker.SelectedIndex == 1;
        if (removeAllUsers && !await ShowStyledConfirmAsync(
            "Odebrat aplikace všem uživatelům?",
            $"Vybráno {chosen.Length} balíčků. Tento zásah odebere aplikace i z ostatních účtů Windows. " +
            "Windows pro ně nedrží lokální kopii – obnovit je půjde jen přes Microsoft Store.",
            "Potvrdit všem uživatelům", "Zrušit", "Rozsah odebrání: všechny účty")) return;
        if (token.IsCancellationRequested || operationGeneration != _navigationGeneration ||
            _section != "debloat") return;
        string preview = string.Join("\n", chosen.Take(24).Select(x => "• " + x.DisplayName));
        if (chosen.Length > 24) preview += $"\n… a dalších {chosen.Length - 24}";
        if (!await ShowStyledConfirmAsync(
            $"Odebrat {chosen.Length} aplikací ({(removeAllUsers ? "všichni uživatelé" : "aktuální uživatel")})?",
            preview, "Spustit", "Zrušit", "Před změnou se vytvoří Restore Point")) return;
        if (token.IsCancellationRequested || operationGeneration != _navigationGeneration ||
            _section != "debloat") return;
        // A failed restore point must never be silently ignored before a
        // potentially destructive removal.
        if (!await WindowsActions.EnsureRecentRestorePointAsync("Spankyho Optimizer - Before Debloater"))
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
