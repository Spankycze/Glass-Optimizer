using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private Window? _window;
    private System.Threading.Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private readonly System.Threading.CancellationTokenSource _lifetimeCts = new();
    private const string SingleInstanceMutexName = @"Local\SpankyhoOptimizer.MainGui.SingleInstance";
    private static readonly string SingleInstanceHandoffPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer",
        "instance-handoff.request");
    internal static readonly string AppVersion = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private const int SwRestore = 9;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;
    private const int SmokeWindowX = -32000;
    private const int SmokeWindowY = -32000;

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    internal static bool IsSmokeUi { get; private set; }

    private static void PrepareSmokeWindow(Window window)
    {
        try
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            SetWindowPos(hwnd, IntPtr.Zero, SmokeWindowX, SmokeWindowY, 1100, 760, SwpNoActivate | SwpNoZOrder);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            appWindow.IsShownInSwitchers = false;
        }
        catch { }
    }

    private static void ShowSmokeWindowWithoutActivation(Window window)
    {
        PrepareSmokeWindow(window);
        try
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            appWindow.Show(false);
        }
        catch
        {
            try
            {
                IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
                ShowWindow(hwnd, SwShowNoActivate);
            }
            catch { }
        }
    }

    public App()
    {
        OpenTelemetryBootstrap.Initialize();
        StartupDiagnostics.Mark("App.Constructor");
        InitializeComponent();
        StartupDiagnostics.Mark("App.InitializeComponent");
        UnhandledException += (_, e) =>
        {
            LogService.Error("startup", $"Unhandled WinUI stage={StartupDiagnostics.LastStage}", e.Exception);
            CrashFingerprintService.Record(e.Exception, "WinUI", StartupDiagnostics.LastStage);
            CrashDumpService.TryWrite("WinUI-" + StartupDiagnostics.LastStage, e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            LogService.Error("startup", $"Fatal AppDomain stage={StartupDiagnostics.LastStage}", ex);
            CrashFingerprintService.Record(ex, "AppDomain", StartupDiagnostics.LastStage);
            CrashDumpService.TryWrite("AppDomain-" + StartupDiagnostics.LastStage, ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogService.Error("startup", "Unobserved task exception", e.Exception);
            CrashFingerprintService.Record(e.Exception, "TaskScheduler", StartupDiagnostics.LastStage);
            e.SetObserved();
        };
        StartupDiagnostics.Mark("App.CrashHooksReady");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        StartupDiagnostics.Mark("OnLaunched.Enter");
        var launchTask = LaunchGuardedAsync();
        StartupDiagnostics.Mark("OnLaunched.TaskCreated");
        SafeTaskService.ForgetDeferred(launchTask, "startup", "Application launch");
        StartupDiagnostics.Mark("OnLaunched.ForgetQueued");
    }

    private async Task LaunchGuardedAsync()
    {
        StartupDiagnostics.Mark("LaunchGuarded.Enter");
        string id = ErrorService.NewCorrelationId();
        StartupDiagnostics.Mark("LaunchGuarded.CorrelationReady");
        StartupDiagnostics.Mark("LaunchGuarded.ScopeDeferred");
        try { await LaunchCoreAsync(id); }
        catch (Exception ex)
        {
            LogService.Error("startup", $"Launch failed stage={StartupDiagnostics.LastStage} id={id}", ex);
            CrashDumpService.TryWrite("Launch-" + id, ex);
            Environment.Exit(70);
        }
    }

    private async Task LaunchCoreAsync(string startupCorrelationId)
    {
        StartupDiagnostics.Mark("LaunchCore.Start");
        StartupDiagnostics.LogEnvironment(AppVersion);
        StartupDiagnostics.Mark("CommandLine");
        string[] cli = Environment.GetCommandLineArgs();

        if (HasArg(cli, "--automatic-update-popup"))
        {
            string? manifestArgument = Array.Find(cli, x => x.StartsWith("--automatic-update-popup-manifest=", StringComparison.Ordinal));
            AppUpdateManifest? manifest;
            if (manifestArgument != null)
                manifest = AppUpdateService.DeserializePopupManifest(manifestArgument["--automatic-update-popup-manifest=".Length..]);
            else
            {
                AppUpdateCheck check = await AppUpdateService.CheckOfficialGithubAsync(_lifetimeCts.Token);
                manifest = check.Available ? check.Manifest : null;
            }
            if (manifest == null)
            {
                Environment.Exit(2);
                return;
            }
            // PID procesu, který popup pustil: instalátor má nechat doběhnout
            // aplikaci držící soubory, ne popup, který sám čeká na instalátor.
            int popupSourcePid = 0;
            string? sourceArgument = Array.Find(cli, x => x.StartsWith("--automatic-update-popup-source=", StringComparison.Ordinal));
            if (sourceArgument != null &&
                !int.TryParse(sourceArgument["--automatic-update-popup-source=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out popupSourcePid))
                popupSourcePid = 0;
            bool completed = await MainWindow.RunAutomaticAppUpdatePopupAsync(manifest, 0, popupSourcePid);
            Environment.Exit(completed ? 0 : 1);
            return;
        }

        if (HasArg(cli, "--fan-agent"))
        {
            await FanProfileService.RunAgentAsync();
            Environment.Exit(0);
            return;
        }

        if (HasArg(cli, "--ai-agent"))
        {
            await FanProfileService.RunAiAgentAsync();
            Environment.Exit(0);
            return;
        }

        if (HasArg(cli, "--fan-watchdog"))
        {
            await FanProfileService.RunWatchdogAsync();
            Environment.Exit(0);
            return;
        }

        if (HasArg(cli, "--request-exit"))
        {
            await RequestPrimaryInstanceExitAsync();
            Environment.Exit(0);
            return;
        }

        bool startupHotPathSmoke = HasArg(cli, "--startup-hotpath-smoke");
        bool startupIsolatedBundle = HasArg(cli, "--startup-isolated-smoke-bundle");
        bool runtimeReadyProbe = cli.Any(x => x.StartsWith("--runtime-ready-file=", StringComparison.OrdinalIgnoreCase));
        bool safeModeStartup = HasArg(cli, "--safe-mode");
        bool openSectionLaunch = cli.Any(x => x.StartsWith("--open-section=", StringComparison.OrdinalIgnoreCase));
        bool nonStartupSmokeLaunch = cli.Any(x => x.Contains("smoke", StringComparison.OrdinalIgnoreCase)) &&
                                     !startupHotPathSmoke &&
                                     !startupIsolatedBundle;
        if (safeModeStartup)
            await WaitForSafeModeHandoffAsync(cli);
        bool normalGuiLaunch = cli.Length <= 1 || safeModeStartup || (openSectionLaunch && !nonStartupSmokeLaunch);

        if (normalGuiLaunch && !await AcquireSingleInstanceWithHandoffAsync())
        {
            LogService.Info("startup", "SECOND_INSTANCE_HANDOFF_FAILED");
            Environment.Exit(0);
            return;
        }

        if (cli.Length <= 1 || startupHotPathSmoke || startupIsolatedBundle || runtimeReadyProbe || safeModeStartup ||
            (openSectionLaunch && !nonStartupSmokeLaunch))
        {
            await LaunchNormalStartupAsync(cli, startupHotPathSmoke || startupIsolatedBundle, startupCorrelationId);
            return;
        }

        await LaunchCoreLegacyAsync();
    }


}
