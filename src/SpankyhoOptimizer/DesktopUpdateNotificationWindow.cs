using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

internal sealed record DesktopUpdateProgress(int Percent, string Status, string? Detail = null);
internal sealed record DesktopUpdateCompletion(
    string Status,
    string PrimaryText,
    Func<Task>? PrimaryAction = null,
    string? Detail = null,
    Func<IProgress<DesktopUpdateProgress>, CancellationToken, Task>? PrimaryProgressAction = null);

internal sealed partial class DesktopUpdateNotificationWindow : Window
{
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private const int WindowWidth = 480;
    private const int SwShowNoActivate = 4;

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private readonly Func<IProgress<DesktopUpdateProgress>, CancellationToken, Task<DesktopUpdateCompletion>> _downloadAction;
    private readonly CancellationTokenSource _cts = new();
    private readonly TextBlock _status;
    private readonly TextBlock _detail;
    private readonly TextBlock _percent;
    private readonly Border _fill;
    private readonly Border _track;
    private Storyboard? _fillAnimation;
    private readonly Button _primary;
    private readonly Button _secondary;
    private Func<Task>? _completionAction;
    private Func<IProgress<DesktopUpdateProgress>, CancellationToken, Task>? _completionProgressAction;
    private readonly PopupChromeState _chrome = new();
    private bool _busy;
    private bool _automaticUpdate;
    private long _downloadGeneration;
    private bool _closed;
    private bool _ctsDisposed;
    internal bool CompletedSuccessfully { get; private set; }
    private readonly int _stackIndex;
    private readonly bool _visualPreview;

    public DesktopUpdateNotificationWindow(
        string category,
        string title,
        string version,
        string description,
        Func<IProgress<DesktopUpdateProgress>, CancellationToken, Task<DesktopUpdateCompletion>> downloadAction,
        int stackIndex = 0,
        bool visualPreview = false)
    {
        _downloadAction = downloadAction;
        _stackIndex = Math.Max(0, stackIndex);
        _visualPreview = visualPreview;
        Title = "Glass Optimizer";
        ExtendsContentIntoTitleBar = true;

        var root = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 18, 22, 29)),
            Padding = new Thickness(6),
            RequestedTheme = ElementTheme.Dark
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            // Quiet neutral edge, no bright blue decorative border.
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 64, 64, 64)),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 28, 34, 44)),
            Padding = new Thickness(0)
        };
        root.Children.Add(card);

        var body = new StackPanel { Spacing = 5 };

        card.Child = new Border { Padding = new Thickness(14, 10, 14, 10), Child = body };

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
        var logo = new Image
        {
            Width = 36,
            Height = 36,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (File.Exists(logoPath))
            logo.Source = new BitmapImage(new Uri(logoPath))
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = 36
            };
        header.Children.Add(new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 48, 48)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 80, 80, 80)),
            BorderThickness = new Thickness(1),
            Child = logo
        });

        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 244, 249, 252))
        });
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        body.Children.Add(header);

        var statusRow = new Grid();
        statusRow.ColumnDefinitions.Add(new ColumnDefinition());
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _status = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 206, 206, 206)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _percent = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 83, 252, 24)),
            Margin = new Thickness(10, 0, 0, 0)
        };
        statusRow.Children.Add(_status);
        Grid.SetColumn(_percent, 1);
        statusRow.Children.Add(_percent);
        body.Children.Add(statusRow);

        _track = new Border
        {
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 20, 36, 24)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 75, 54)),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _fill = new Border
        {
            Width = 0,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 83, 252, 24)),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _track.Child = _fill;
        body.Children.Add(_track);

        _detail = new TextBlock
        {
            Text = "",
            Visibility = Visibility.Collapsed,
            FontSize = 13,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 206, 206, 206)),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        };
        body.Children.Add(_detail);

        var buttons = new Grid { ColumnSpacing = 9 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        _secondary = BuildButton("Později", false);
        _primary = BuildButton("Stáhnout", true);
        _secondary.Click += (_, _) =>
        {
            if (_busy) _cts.Cancel();
            Close();
        };
        _primary.Click += (_, _) => SafeTaskService.Forget(
            OnPrimaryAsync(),
            "update",
            "Desktop update notification action");
        buttons.Children.Add(_secondary);
        Grid.SetColumn(_primary, 1);
        buttons.Children.Add(_primary);
        body.Children.Add(buttons);

        Content = root;
        Activated += (_, _) => ConfigureWindow();
        Closed += (_, _) =>
        {
            _closed = true;
            _fillAnimation?.Stop();
            _fillAnimation = null;
            _completionAction = null;
            _completionProgressAction = null;
            try { _cts.Cancel(); } catch { }
            DisposeCancellationWhenIdle();
        };
    }


}
