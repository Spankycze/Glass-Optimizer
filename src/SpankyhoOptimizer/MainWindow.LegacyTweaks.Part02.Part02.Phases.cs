using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private StackPanel BuildGhostUsbPanelPhase(IReadOnlyList<string> ids)
    {
        var stack = new StackPanel { Spacing = 7 };

        if (ids.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Žádná odpojená USB/HID zařízení nebyla nalezena.",
                Foreground = SuccessBrush()
            });
            return stack;
        }

        foreach (string id in ids)
        {
            stack.Children.Add(new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.1 : 1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7),
                Child = new TextBlock
                {
                    Text = id,
                    FontSize = 11.5,
                    Foreground = TextPrimaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        stack.Children.Add(PrimaryQuickButton("Clean", async () =>
        {
            if (!await ShowStyledConfirmAsync(
                    "Vyčistit odpojená USB/HID zařízení?",
                    $"Bude bezpečně znovu ověřeno a odebráno až {ids.Count} odpojených položek. Připojené zařízení se neodebere.",
                    "Clean", "Zrušit", "USB / HID"))
                return;

            int removed = 0;
            int skipped = 0;
            foreach (string id in ids)
            {
                try
                {
                    await GhostUsbService.RemoveAsync(id);
                    removed++;
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("už není odpojené", StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                }
            }

            ShowActionFeedback("USB Cleaner", ActionFeedbackKind.Verified,
                $"Odebráno {removed} odpojených položek" + (skipped > 0 ? $" • {skipped} mezitím připojeno a přeskočeno" : string.Empty) + ".");
            await RefreshUsbSectionAsync();
        }));

        return stack;
    }
}

