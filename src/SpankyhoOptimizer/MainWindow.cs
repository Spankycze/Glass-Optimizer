using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{
    private readonly TweakEngine _engine = new TweakEngine();
    private readonly ConcurrentDictionary<string, List<TweakDefinition>> _tweakCache = new();
    private readonly ConcurrentDictionary<string, DateTime> _tweakCacheTime = new();

    private static readonly List<TweakDefinition> EmptyComponentTweaks = new(0);
    private List<TweakDefinition> _tweaks = new List<TweakDefinition>();

    private string _section = "overview";
    private TweakViewMode _tweakViewMode = TweakViewMode.Manual;

    private string? _sub;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _idleCacheTrimCts;
    private CancellationTokenSource? _upstreamUpdateCts;
    private int _startupUpstreamCheckStarted;
    private DateTime _lastNavigationUtc = DateTime.UtcNow;
    private string? _lastNavigationErrorId;
    private int _navigationFailureCount;
    internal int NavigationFailureCount => Volatile.Read(ref _navigationFailureCount);

    private int _navigationGeneration;
    private int _titlebarThemeGeneration;
    private int _dirtyRefreshQueued;
    private bool _deferredWindowSetupCompleted;
    private bool _startupTitlebarThemeCompleted;
    private bool _startupTitlebarNativeApplied;
    private IntPtr _windowHandle;
    // ConfigureWindow resolves AppWindow once. Reuse its native projection
    // for startup caption/Glass work instead of resolving HWND twice more.
    private AppWindow? _cachedCaptionAppWindow;
    private AppWindowTitleBar? _cachedCaptionTitleBar;
    // Native inactive/active caption colors are independent of window focus.
    // DWM switches between the two palettes itself; rewriting unchanged
    // WinRT colors on every activation costs 18–26ms on this machine.
    private (Windows.UI.Color Foreground, Windows.UI.Color Inactive,
        Windows.UI.Color Hover, Windows.UI.Color Pressed)? _appliedNativeCaptionColors;
    private int _nativeCaptionColorApplyCount;
    private int _nativeCaptionColorSkipCount;

    private readonly Dictionary<string, string[]> _subOptions = new Dictionary<string, string[]>();
    private readonly Dictionary<string, Button[]> _subSelectorCache = new(StringComparer.OrdinalIgnoreCase);

    private Grid RootGrid;

    private Grid AppTitleBar;

    private StackPanel PageHost;

    private ScrollViewer _pageScroll;

    private StackPanel TopActions;

    private StackPanel ContentStack;
    private Grid _contentLayerHost;
    private readonly Queue<StackPanel> _detachedNavigationHosts = new();
    // Reuse one fully cleaned WinUI host instead of allocating a native
    // panel/composition backing object on each large-page navigation.
    private StackPanel? _recycledNavigationHost;
    // Keep the fully rendered System Tweaks tree attached to its own collapsed
    // host between section visits. Unlike child-by-child reparenting, this
    // preserves native XAML composition/virtualization state while cached.
    private StackPanel? _persistentSystemHost;
    private StackPanel? _persistentPowerHost;
    private int _powerHostIdleDetachQueued;
    private static readonly TimeSpan PowerHostIdleDetachDelay = TimeSpan.FromMilliseconds(1400);
    private int _inPlaceNavigationClears;
    private int _reusedNavigationHosts;
    // Last panel a cached element was successfully added to. An unrealized host reports neither
    // VisualTreeHelper nor Parent, so this index is the only way to release that owner before the
    // element is attached somewhere else.
    private readonly Dictionary<UIElement, Panel> _cachedElementAttachHosts = new();
    // Debounce resumes on a worker thread while cleanup runs on the UI dispatcher.
    // Atomic reservation ensures neither thread observes a stale queue flag.
    private int _detachedNavigationCleanupQueued;
    private bool TryReserveDetachedNavigationCleanup() =>
        System.Threading.Interlocked.CompareExchange(ref _detachedNavigationCleanupQueued, 1, 0) == 0;
    private void ReleaseDetachedNavigationCleanup() =>
        System.Threading.Volatile.Write(ref _detachedNavigationCleanupQueued, 0);

    private Border ActionBar;

    private TextBlock DirtyText;

    private StackPanel SubSelectorHost;

    private TextBlock PageTitle;

    private TextBlock PageSubtitle;

    private TextBlock AdminBadge;
    private bool _initialSectionNavigationCompleted;


    public MainWindow()
    {
        var (ctorPhase, themeMs) = MainWindowThemePhase();
        MainWindowShellPhase(ctorPhase, themeMs);
    }


}
