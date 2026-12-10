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

    private sealed class DebloatPageState
    {
        internal CancellationToken Token { get; init; }
        internal System.Diagnostics.Stopwatch Perf { get; set; } = null!;
        internal StackPanel Root { get; set; } = null!;
        internal IReadOnlyList<InstalledAppInfo>? Apps { get; set; }
        internal long SnapshotMs { get; set; }
        internal DebloatRowViewModel[] Source { get; set; } = Array.Empty<DebloatRowViewModel>();
        internal long RowsMs { get; set; }
        internal ItemsRepeater Repeater { get; set; } = null!;
        internal ScrollViewer List { get; set; } = null!;
        internal int FilterMode { get; set; }
        internal string Query { get; set; } = string.Empty;
        internal Button[] FilterButtons { get; set; } = Array.Empty<Button>();
        internal StackPanel FilterStrip { get; set; } = null!;
        internal TextBlock CountText { get; set; } = null!;
        internal TextBox Search { get; set; } = null!;
        internal Button RemoveButton { get; set; } = null!;
        internal TextBlock Summary { get; set; } = null!;
        internal int RecommendedCount { get; set; }
    }

    private bool TryBuildDebloatLoading(DebloatPageState state)
    {
        state.Perf = System.Diagnostics.Stopwatch.StartNew();
        state.Root = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        // Prefer the lightweight state.Summary snapshot for first paint. Persistent logo-map
        // hydration performs disk I/O and File.Exists checks and belongs in the deferred enrichment path.
        state.Apps = InstalledAppService.TryGetMemorySnapshot(includeLogos: false);
        state.SnapshotMs = state.Perf.ElapsedMilliseconds;
        if (state.Apps == null)
        {
            Microsoft.UI.Xaml.FrameworkElement loadingHero;
            if (_prewarmedDebloatLoadingHero != null &&
                _prewarmedDebloatThemePreference == _themePreference)
            {
                loadingHero = _prewarmedDebloatLoadingHero;
                _prewarmedDebloatLoadingHero = null;
                _prewarmedDebloatThemePreference = null;
            }
            else
            {
                loadingHero = BuildModernSectionHero(
                    "debloat",
                    "Debloater",
                    "Bezpečný správce aplikací s doporučeným výběrem, seznamem ponechaných aplikací a chráněnými balíky.",
                    "ČIŠTĚNÍ APLIKACÍ",
                    "Načítám nainstalované aplikace…");
            }

            state.Root.Children.Add(loadingHero);
            ContentStack.Children.Add(state.Root);
            int coldGeneration = _navigationGeneration;
            SafeTaskService.Forget(LoadDebloatAfterFirstFrameAsync(state.Token, coldGeneration), "debloat", "Load installed state.Apps");
            return true;
        }
        return false;
    }

    private void BuildDebloatRowsPhase(DebloatPageState state)
    {
        state.Token.ThrowIfCancellationRequested();
        state.Source = GetDebloatRows(state.Apps);
        foreach (var vm in state.Source)
            _debloatKeep[vm.Source.PackageFullName] = vm.Keep;
        state.RowsMs = state.Perf.ElapsedMilliseconds - state.SnapshotMs;
    }

    private void BuildDebloatShell(DebloatPageState state)
    {
        state.Repeater = new ItemsRepeater
        {
            ItemTemplate = DebloatRowTemplate(),
            Layout = new StackLayout { Spacing = 0 },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        state.List = new ScrollViewer
        {
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = state.Repeater
        };

        state.FilterMode = 0;
        state.Query = string.Empty;
        state.FilterButtons = new Button[3];
        state.FilterStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        state.CountText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.Search = new TextBox
        {
            PlaceholderText = "Hledat aplikaci…",
            MinWidth = 210,
            MaxWidth = 260,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 4, 12, 4),
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush()
        };
        state.Search.HorizontalAlignment = HorizontalAlignment.Right;
        state.RemoveButton = PrimaryQuickButton("Odebrat vybrané", () => RemoveSelectedDebloatAsync(state.Source, state.Token));
        state.RemoveButton.MinWidth = 170;
        state.Summary = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        };
    }
}

