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
        StartupDiagnostics.Mark("MainWindow.CtorEnter");
        var ctorPhase = Stopwatch.StartNew();
        Title = "Glass Optimizer";
        // Do not instantiate UISettings on the constructor hot path. The first Activated event
        // refreshes the OS animation preference immediately after the window becomes visible.
        long themeStartMs = ctorPhase.ElapsedMilliseconds;
        // Optimizer has ONE user-facing appearance: dark Glass. The legacy
        // palette system remains internal for contrast and visual regression
        // tests; old saved user theme choices must not change startup UI.
        // Read-only: do not rewrite or delete the user's old registry setting.
        _themePreference = AppThemePreference.Dark;
        long themePreferenceMs = ctorPhase.ElapsedMilliseconds - themeStartMs;
        _darkTheme = AppThemeService.ResolveDark(_themePreference);
        long themeDarkMs = ctorPhase.ElapsedMilliseconds - themeStartMs - themePreferenceMs;
        _themePalette = AppThemeEngine.Resolve(_themePreference, _darkTheme);
        long themePaletteMs = ctorPhase.ElapsedMilliseconds - themeStartMs - themePreferenceMs - themeDarkMs;
        ResetThemeBrushCaches();
        long themeResetMs = ctorPhase.ElapsedMilliseconds - themeStartMs - themePreferenceMs - themeDarkMs - themePaletteMs;
        long themeResourcesMs = 0;
        long themeMs = ctorPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"THEME_STARTUP_PHASE preferenceMs={themePreferenceMs} darkMs={themeDarkMs} paletteMs={themePaletteMs} resetMs={themeResetMs} resourcesMs={themeResourcesMs} totalMs={themeMs-themeStartMs} deferredResources=true");
        // Normálně startujeme na Přehledu. Tray agent může požádat o přímé otevření konkrétní sekce.
        string? openSectionArg = Array.Find(
            Environment.GetCommandLineArgs(),
            x => x.StartsWith("--open-section=", StringComparison.OrdinalIgnoreCase));
        _section = openSectionArg != null
            ? openSectionArg.Substring("--open-section=".Length).Trim()
            : "overview";
        if (string.IsNullOrWhiteSpace(_section))
            _section = "overview";
        _sub = null;
        // Never delete large Exostenza payloads on the cold-start UI path.
        // Pending cleanup is scheduled after first render and runs on a worker thread.
        BuildShell();
        long shellMs = ctorPhase.ElapsedMilliseconds;
        ConfigureWindow();
        long windowMs = ctorPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"MAINWINDOW_CTOR themeMs={themeMs} shellMs={shellMs - themeMs} windowMs={windowMs - shellMs} totalMs={windowMs}");
Closed += (_, _) =>
        {
            // Window cleanup must run even if persisting the last UI position fails.
            try { UiStateService.Save(new UiState(_section, _sub, "Manual")); }
            finally { CleanupWindowResources(); }
        };
        Activated += (_, e) =>
        {
            if (_windowLifetimeCts.IsCancellationRequested) return;
            bool nextTelemetryActive = e.WindowActivationState != WindowActivationState.Deactivated;
            bool activationChanged = _windowTelemetryActive != nextTelemetryActive;
            if (activationChanged)
                Interlocked.Increment(ref _liveMetricsActivationEpoch);
            _windowTelemetryActive = nextTelemetryActive;
            if (_windowTelemetryActive)
            {
                if (_section == "overview") SignalLiveMetricsWake();
                UiMotionSettingsService.RefreshSystemPreference();
            }

            // A desktop updater popup is a separate top-level window. The main Optimizer must keep
            // exactly the same glass/titlebar surfaces when it becomes inactive; otherwise DWM can
            // briefly restore an opaque inactive caption and WinUI can expose fallback card colors.
            // Repeated CodeActivated/PointerActivated events with unchanged focus
            // must not rewrite DWM/titlebar properties or rebuild 21 sidebar visuals.
            // The initial activation still primes native glass before first paint.
            if (UseGlassChrome && (activationChanged || !_customTitleBarPrimed))
            {
                ApplyWindowTitleBarTheme();
                QueueGlassActivationRepair();
            }
        };
        StartupDiagnostics.Mark("MainWindow.HandlersReady");
        RootGrid.Loaded += (_, _) =>
        {
            // Finalize rowless geometry with the real loaded size. The first SizeChanged can
            // arrive before ActualHeight is committed, which previously left Overview at 0 px.
            UpdateRowlessShellGeometry(RootGrid.ActualWidth, null, RootGrid.ActualHeight);
            // Theme resource mutation is intentionally deferred until after first paint.
            SafeTaskService.ForgetDeferred(ApplyStartupThemeResourcesAfterFirstRenderAsync(), "performance", "Deferred startup theme resources");
            // Warm cheap backend metadata/probes away from the first Overview snapshot.
            SafeTaskService.ForgetDeferred(WarmStartupMetadataAfterFirstRenderAsync(), "performance", "Deferred startup metadata warmup");
            // Non-Overview section factories/catalogs are intentionally on-demand. Warming them at
            // startup wasted CPU/RAM and competed with the first usable frame.
            // Custom titlebar geometry is reserved before first paint in ConfigureWindow to avoid a visible header jump.
            // Child content is attached here after activation so WinUI cold-init does not block startup.
            // Caption colors are applied by ActivateCustomTitleBarNow; do not schedule a second
            // AppWindow.TitleBar pass a few hundred milliseconds later.
            // Do not build custom titlebar children inside Window.Activate()/Loaded.
            // Geometry is already reserved, so a next-tick attach cannot move the header.
            // A usable drag region outranks sidebar/data warmup. High-priority
            // registration after Loaded keeps Window.Activate safe while allowing
            // the first mouse drag before background UI jobs consume the queue.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, ActivateCustomTitleBarNow);
            DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                CompleteDeferredShellBackdrop);
            SafeTaskService.Forget(
                ScheduleDeferredSidebarAfterFirstRenderAsync(),
                "performance",
                "Deferred sidebar");
            SafeTaskService.ForgetDeferred(ScheduleDeferredWindowSetupAfterFirstRenderAsync(), "performance", "Deferred window setup");
            SafeTaskService.Forget(ShowSectionAsync(_section), "navigation", "Initial section load");
            // Section-specific catalogs and control factories now warm strictly on demand.
            // Overview startup only keeps its live telemetry and genuinely required background jobs.
            SafeTaskService.ForgetDeferred(StartLiveMetricsAfterFirstRenderAsync(), "performance", "Deferred live metrics");
            SafeTaskService.ForgetDeferred(CheckUpstreamUpdatesOnStartupAsync(), "upstream", "Startup GitHub update check");
            SafeTaskService.ForgetDeferred(CheckDesktopUpdateNotificationsAsync(), "update", "Desktop glass update notifications");
            SafeTaskService.ForgetDeferred(RunCursorStartupWatchdogAsync(), "cursor", "Cursor startup watchdog");
            if (GpuDriverService.HasPendingExostenzaCleanup)
                SafeTaskService.ForgetDeferred(CleanupPendingExostenzaAfterFirstRenderAsync(), "drivers", "Deferred Exostenza cleanup");
            // Keep startup lean: section-specific UI/backend warmups now happen when that section opens.
            // Only the active Overview telemetry and the idle cache trimmer stay alive after first paint.
            SafeTaskService.ForgetDeferred(RunIdleCacheTrimLoopAsync(), "performance", "Idle UI cache trim");
        };
    }


}
