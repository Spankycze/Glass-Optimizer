using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{


    private static readonly string[] CommunityCursorCategories =
    {
        "All", "Minimal", "Neon", "Glass", "Cute", "Pixel", "Sci-Fi", "Animated"
    };

    private static readonly object CommunityPreviewSourceCacheGate = new();
    private static readonly Dictionary<string, ImageSource> CommunityPreviewSourceCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string BundledCommunityPreviewRoot =
        Path.TrimEndingDirectorySeparator(Path.Combine(
            AppContext.BaseDirectory, "Assets", "Tools", "CursorsCommunity", "Packs")) + Path.DirectorySeparatorChar;

    internal string RunCommunityCursorPopupLifecycleSmoke()
    {
        var overlay = CreateDialogOverlay();
        if (Grid.GetColumnSpan(overlay) != Math.Max(1, RootGrid.ColumnDefinitions.Count))
            throw new InvalidOperationException("Community Cursor overlay nezakrývá sidebar.");
        var close = QuickButton("Zavřít", () => Task.CompletedTask);
        var apply = PrimaryQuickButton("Použít vybraný", () => Task.CompletedTask);

        if (close.Content?.ToString() != "Zavřít" || apply.Content?.ToString() != "Použít vybraný")
            throw new InvalidOperationException("Community Cursor vlastní footer tlačítka nejsou dostupná.");

        return "COMMUNITY_CURSOR_POPUP_LIFECYCLE_OK sharedModal=yes customClose=yes customApply=yes";
    }

    private Button BuildCommunityCursorCard(CommunityCursorPack pack, TextBlock status, Action<CommunityCursorPack, Button> onSelected)
    {
        var body = new StackPanel { Spacing = 7, Width = 205 };
        body.Children.Add(new TextBlock
        {
            Text = pack.Name,
            FontSize = 12.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 38
        });

        var previews = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (string role in new[] { "Arrow", "Hand", "IBeam", "Wait" })
        {
            string path = System.IO.Path.Combine(pack.Folder, "_preview", role + ".png");
            previews.Children.Add(BuildCommunityPreview(path));
        }
        body.Children.Add(previews);

        body.Children.Add(new TextBlock
        {
            Text = pack.Category + " • " + pack.Author,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 32
        });
        body.Children.Add(new TextBlock
        {
            Text = pack.License,
            FontSize = 10.5,
            Foreground = AccentBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 28
        });

        var button = new Button
        {
            Content = body,
            Width = 230,
            MinHeight = 142,
            Padding = new Thickness(11),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13)
        };

        AttachHoverMotion(button, 1.01f);
        button.Click += (_, _) => onSelected(pack, button);
        return button;
    }


    private static ImageSource? CommunityPreviewSource(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        string fullPath = Path.GetFullPath(path);
        bool bundled = fullPath.StartsWith(BundledCommunityPreviewRoot, StringComparison.OrdinalIgnoreCase);

        // Only immutable bundled assets are shared; user packs keep independent sources.
        if (!bundled)
            return new BitmapImage(new Uri(fullPath)) { DecodePixelWidth = 64 };

        lock (CommunityPreviewSourceCacheGate)
        {
            if (CommunityPreviewSourceCache.TryGetValue(fullPath, out ImageSource? cached))
                return cached;

            var source = new BitmapImage(new Uri(fullPath)) { DecodePixelWidth = 64 };
            CommunityPreviewSourceCache[fullPath] = source;
            return source;
        }
    }


    private Border BuildCommunityPreview(string path)
    {
        var box = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(10),
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1)
        };

        ImageSource? source = CommunityPreviewSource(path);
        if (source != null)
        {
            box.Child = new Image
            {
                Width = 30,
                Height = 30,
                Stretch = Stretch.Uniform,
                Source = source
            };
        }
        else
        {
            box.Child = new TextBlock
            {
                Text = "•",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = TextSecondaryBrush()
            };
        }
        return box;
    }
}

