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

    private void BuildDebloatDialogControlsPhase(DebloatDialogState state)
    {
        state.Risk.SelectedIndex = 0;
        state.Scope = new ComboBox { MinWidth = 150, ItemsSource = new[] { "Aktuální uživatel", "Všichni uživatelé" }, SelectedIndex = 0 };
        state.Search = new TextBox
        {
            PlaceholderText = "Hledat aplikaci, vydavatele…",
            MinWidth = 190,
            MaxWidth = 240,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 2, 10, 2),
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush()
        };
        state.Query = string.Empty;
        state.Count = new TextBlock { Foreground = TextSecondaryBrush(), FontSize = 12.5 };
        state.ListHost = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            MaxHeight = 520,
            ItemsPanel = UiResourceService.Get<ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")
        };
        state.Filtered = state.Apps.ToList();
    }
}
