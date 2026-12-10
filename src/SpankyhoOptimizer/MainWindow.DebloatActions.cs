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
    private Dictionary<string, bool>? _debloatKeepStore;

    private Dictionary<string, bool> _debloatKeep =>
        _debloatKeepStore ??= LoadDebloatKeepStore();

    private static string DebloatKeepPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer", "State", "debloat-keep.txt");

    private static Dictionary<string, bool> LoadDebloatKeepStore()
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(DebloatKeepPath)) return result;
            foreach (string line in File.ReadAllLines(DebloatKeepPath))
            {
                string package = line.Trim();
                if (package.Length > 0) result[package] = true;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("debloat", "Debloat keep-list load failed", ex);
        }
        return result;
    }

    private Task SaveDebloatKeepStoreAsync()
    {
        // Capture the current choice on the UI dispatcher; disk I/O and
        // read-back verification must never block the checkbox interaction.
        string[] expected = _debloatKeep
            .Where(x => x.Value)
            .Select(x => x.Key)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string path = DebloatKeepPath;
        return Task.Run(() => PersistDebloatKeepStore(path, expected));
    }

    private static void PersistDebloatKeepStore(string path, string[] expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFileService.WriteText(path, string.Join(Environment.NewLine, expected));
        string[] persisted = File.Exists(path)
            ? File.ReadAllLines(path)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : Array.Empty<string>();

        if (!persisted.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Debloater keep-list read-back nepotvrdil uložené výjimky.");
    }
    private async Task RemoveSelectedDebloatAsync(IReadOnlyList<DebloatRowViewModel> rows, CancellationToken token)
    {
        int operationGeneration = _navigationGeneration;
        var chosen = rows.Where(x => x.Remove && IsDebloatSelectable(x.Source))
            .Select(x => x.Source)
            .OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        if (chosen.Length == 0)
        {
            await ShowStyledInfoAsync("Debloater", "Nejdřív zaškrtni aplikace, které chceš odebrat.");
            return;
        }
        // Persist the user's exceptions before any destructive action.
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

    // The removal journal stores the human-readable name only in its Started
    // row, which is the last place an uninstalled package is still described
    // by it; absent that row the package name is the honest fallback.
    private static string? DebloatJournalDisplayName(OperationJournalEntry[] journal, string id)
    {
        string? detail = journal.FirstOrDefault(x => x.Id == id && x.Area == "debloat" &&
            x.Action == "remove" && x.State == "Started")?.Detail;
        if (string.IsNullOrWhiteSpace(detail)) return null;
        int scope = detail.IndexOf("; rozsah:", StringComparison.OrdinalIgnoreCase);
        return (scope > 0 ? detail[..scope] : detail).Trim();
    }

    private async Task RestoreDebloatAsync(string packageFullName, string? displayName)
    {
        int operationGeneration = _navigationGeneration;
        DebloatResult result;
        try
        {
            result = await DebloatService.RestoreAsync(packageFullName, displayName);
        }
        catch (OperationCanceledException)
        {
            ShowActionFeedback("Debloater", ActionFeedbackKind.Failed, "Obnovení aplikace bylo zastaveno.");
            return;
        }
        ShowActionFeedback("Debloater",
            result.Success ? ActionFeedbackKind.Verified : ActionFeedbackKind.Failed,
            $"{result.App.DisplayName}: {result.Message}");
        if (!result.Success) return;
        // A re-registered package belongs to the inventory again, so the list
        // the user is looking at has to read its source once more.
        InstalledAppService.InvalidateCache();
        if (operationGeneration == _navigationGeneration && _section == "restore")
            await ShowSectionAsync("restore");
    }

    private FrameworkElement BuildInstalledAppRow(InstalledAppInfo app, CheckBox check)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(check);
        var iconBox = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(10), Background = AccentSoftBrush() };
        if (!string.IsNullOrWhiteSpace(app.LogoPath) && File.Exists(app.LogoPath))
        {
            try { var img = new Image { Width = 28, Height = 28 }; img.Source = new BitmapImage(new Uri(app.LogoPath)) { DecodePixelWidth = 28 }; iconBox.Child = img; }
            catch { iconBox.Child = new FontIcon { Glyph = "\uE71D", Foreground = AccentBrush() }; }
        }
        else
        {
            iconBox.Child = new FontIcon { Glyph = "\uE71D", Foreground = AccentBrush() };
            bool logoRequested = false;
            iconBox.Loaded += (_, _) =>
            {
                if (logoRequested) return;
                logoRequested = true;
                SafeTaskService.Forget(
                    LoadInstalledAppLogoAsync(), "debloat", "Lazy installed app logo");
            };
            async Task LoadInstalledAppLogoAsync()
            {
                try
                {
                    string? lazy = await InstalledAppService.GetLogoPathAsync(app.PackageFullName);
                    if (!string.IsNullOrWhiteSpace(lazy) && File.Exists(lazy))
                    {
                        var img = new Image { Width = 28, Height = 28, Source = new BitmapImage(new Uri(lazy)) { DecodePixelWidth = 28 } };
                        iconBox.Child = img;
                    }
                }
                catch { }
            }
        }
        Grid.SetColumn(iconBox, 1); grid.Children.Add(iconBox);
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        title.Children.Add(new TextBlock { Text = app.DisplayName, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap });
        if (app.Recommended) title.Children.Add(Badge("Doporučené", "SpankySuccessBrush"));
        if (app.Protected) title.Children.Add(Badge("Chráněné", "SpankyWarningBrush"));
        else if (app.Risk == DebloatRisk.Advanced) title.Children.Add(Badge("Pokročilé", "SpankyWarningBrush"));
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = $"{app.CategoryLabel} • {app.RiskLabel} • {app.Publisher}", FontSize = 11.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = app.Reason, FontSize = 11, Foreground = TextSecondaryBrush(), Opacity = .82, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 2); grid.Children.Add(text);
        var row = new Border { Background = SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = new Thickness(0, 0, 0, _darkTheme ? 1.1 : 1), CornerRadius = new CornerRadius(0), Padding = new Thickness(10, 8, 10, 8), Child = grid }; AttachHoverMotion(row, 1.004f); return row;
    }

    internal Task RunDebloatDialogFilterSmokeAsync()
    {
        // Read-only: exercises the real manual selection controls without
        // ever displaying the destructive confirmation or uninstalling apps.
        InstalledAppInfo[] sample =
        [
            new("Smoke.Safe", "Smoke.Safe_1_test", "Smoke.Safe_family", "Smoke Bezpečná",
                "Test", null, true, DebloatCategory.ThirdParty, DebloatRisk.Safe, false, "safe"),
            new("Smoke.Optional", "Smoke.Optional_1_test", "Smoke.Optional_family", "Smoke Optional",
                "Test", null, false, DebloatCategory.ThirdParty, DebloatRisk.Optional, false, "optional"),
            new("Smoke.Advanced", "Smoke.Advanced_1_test", "Smoke.Advanced_family", "Smoke Advanced",
                "Test", null, false, DebloatCategory.MicrosoftExtras, DebloatRisk.Advanced, false, "advanced"),
            new("Smoke.Protected", "Smoke.Protected_1_test", "Smoke.Protected_family", "Smoke Protected",
                "Test", null, false, DebloatCategory.System, DebloatRisk.Protected, true, "protected")
        ];
        return ShowInstalledDebloatDialogAsync(sample, _windowLifetimeCts.Token, smokeOnly: true);
    }

    private static bool IsDebloatSelectable(InstalledAppInfo app) =>
        !app.Protected && app.Risk != DebloatRisk.Protected &&
        !InstalledAppService.IsProtectedPackageName(app.PackageName) &&
        !string.IsNullOrWhiteSpace(app.PackageName) &&
        !string.IsNullOrWhiteSpace(app.PackageFullName) &&
        app.PackageFullName.StartsWith(app.PackageName + "_", StringComparison.OrdinalIgnoreCase);

    private static bool IsRecommendedDebloatSelection(
        InstalledAppInfo app, IReadOnlyDictionary<string, bool> keep)
        => app.Recommended && IsDebloatSelectable(app) &&
           !(keep.TryGetValue(app.PackageFullName, out bool saved) && saved);

}
