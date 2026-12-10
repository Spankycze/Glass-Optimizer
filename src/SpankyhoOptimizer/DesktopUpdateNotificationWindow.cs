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

        var (root, body) = BuildUpdateNotificationLayout(title);
        (_status, _percent) = BuildUpdateStatusRow(body);
        (_track, _fill, _detail) = BuildUpdateProgressArea(body);
        (_primary, _secondary) = BuildUpdateButtons(body);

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
