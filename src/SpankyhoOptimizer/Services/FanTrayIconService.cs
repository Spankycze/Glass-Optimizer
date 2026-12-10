using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public enum FanTrayAction
{
    None,
    ToggleAuto65,
    Set700,
    Set1100,
    Set1620,
    Set2100,
    OpenFans,
    RestartAgent
}

public enum FanTrayState
{
    Ok,
    Warning,
    Error
}

public sealed partial class FanTrayIconService : IDisposable
{
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NotifyIconVersion4 = 4;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint PmRemove = 0x0001;
    private const uint WmNull = 0x0000;
    private const uint WmAppTray = 0x8000 + 77;
    private const int WmContextMenu = 0x007B;
    private const int WmRButtonUp = 0x0205;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int GwlpWndProc = -4;
    private const uint MfString = 0x00000000;
    private const uint MfDisabled = 0x00000002;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;
    private const int IdiError = 32513;
    private const int IdiWarning = 32515;

    private const uint CmdAuto65 = 1001;
    private const uint Cmd700 = 1002;
    private const uint Cmd1100 = 1003;
    private const uint Cmd1620 = 1004;
    private const uint Cmd2100 = 1005;
    private const uint CmdOpen = 1006;
    private const uint CmdRestart = 1007;

    private readonly IntPtr _window;
    private readonly int _trayIconSize;
    private readonly IntPtr _appIcon;
    private readonly bool _appIconOwned;
    private readonly IntPtr _warningIcon;
    private readonly IntPtr _errorIcon;
    private readonly bool _warningIconOwned;
    private readonly bool _errorIconOwned;
    private readonly uint _id = 1;
    private readonly ConcurrentQueue<FanTrayAction> _actions = new();
    // TrackPopupMenuEx pumps a nested Win32 message loop. Another
    // WM_CONTEXTMENU / WM_RBUTTONUP may re-enter WndProc before it returns.
    private int _contextMenuActive;
    // Both the owner message-loop finally and callers of Dispose() can
    // reach native cleanup. DestroyWindow/DestroyIcon must run at most once.
    private int _disposeCoreStarted;
    // A native double-click delivers first UP, DBLCLK, then another UP.
    // Do not queue three detached OpenFans launches for one user gesture.
    private long _lastFanOpenClickTick = long.MinValue;
    private readonly WindowProc _windowProc;
    private readonly IntPtr _originalWndProc;
    private bool _added;
    private bool _firstUpdateLogged;
    private FanTrayState _state;
    private string? _lastNotifiedTooltip;
    private FanTrayState _lastNotifiedState;
    private DateTime _lastNotifyUtc;
    // Explorer may discard a tray entry while the fan agent continues to run.
    // A failed modify must not spam Shell_NotifyIconW and disk logs every 1.5s.
    private bool _shellRecoveryPending;
    private DateTime _lastShellFailureUtc;
    private DateTime _lastShellFailureLoggedUtc;
    private Thread? _ownerMessageThread;
    private readonly int _ownerManagedThreadId;
    private static long _startupGeneration;
    private static long _activeStartup;

    // FanAgent resumes after await on worker threads, but tray mouse/click
    // messages must be pumped on the HWND-creating thread. GetMessage sleeps
    // while idle, so this dedicated thread is not a polling CPU workload.
    public static FanTrayIconService StartOnMessageThread()
    {
        long startupId = Interlocked.Increment(ref _startupGeneration);
        if (Interlocked.CompareExchange(ref _activeStartup, startupId, 0) != 0)
            throw new InvalidOperationException("Fan tray UI startup is already in progress.");

        var ready = new ManualResetEventSlim();
        (FanTrayIconService? Tray, Exception? Error) outcome = (null, null);
        var handshake = new object();
        bool abandoned = false;
        var worker = new Thread(() =>
        {
            FanTrayIconService? tray;
            try
            {
                tray = new FanTrayIconService();
                tray._ownerMessageThread = Thread.CurrentThread;
            }
            catch (Exception ex)
            {
                outcome = (null, ex);
                ready.Set();
                Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
                return;
            }

            lock (handshake)
            {
                if (abandoned)
                {
                    tray.DisposeCore();
                    Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
                    return;
                }
                outcome = (tray, null);
                ready.Set();
            }
            Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
            tray.RunTrayMessageLoop();
        })
        {
            IsBackground = true,
            Name = "Spankyho Fan Tray UI"
        };
        try { worker.Start(); }
        catch
        {
            Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
            throw;
        }
        if (!ready.Wait(TimeSpan.FromSeconds(5)))
        {
            lock (handshake)
            {
                if (!ready.IsSet)
                {
                    abandoned = true;
                    throw new InvalidOperationException("Fan tray UI did not initialize.");
                }
            }
        }

        if (outcome.Error != null)
            throw new InvalidOperationException("Fan tray UI initialization failed.", outcome.Error);
        return outcome.Tray!;
    }


    public FanTrayIconService()
    {
        _ownerManagedThreadId = Environment.CurrentManagedThreadId;
        _window = CreateWindowExW(
            0,
            "STATIC",
            "Spankyho Fan Agent",
            0,
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (_window == IntPtr.Zero)
            throw new InvalidOperationException("Nelze vytvořit skryté okno pro tray ikonu.");

        // Respect taskbar DPI: loading a fixed 16px raster and letting Explorer
        // upscale it makes the high-contrast mark blurry on 125–200% displays.
        _trayIconSize = GetTrayIconSize();
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico");
        if (!File.Exists(iconPath))
            iconPath = Path.Combine(AppContext.BaseDirectory, "App.ico");

        IntPtr appBrand = File.Exists(iconPath)
            ? LoadImageW(IntPtr.Zero, iconPath, ImageIcon, _trayIconSize, _trayIconSize, LrLoadFromFile)
            : IntPtr.Zero;
        _appIconOwned = appBrand != IntPtr.Zero;
        _appIcon = _appIconOwned ? appBrand : LoadIconW(IntPtr.Zero, (IntPtr)32512);

        // Branded high-contrast tray glyphs keep warning/error visually related to
        // the application. Fall back to Windows stock icons only if assets are absent.
        IntPtr warningBrand = LoadBrandedStatusIcon("TrayWarning.ico");
        IntPtr errorBrand = LoadBrandedStatusIcon("TrayError.ico");
        _warningIconOwned = warningBrand != IntPtr.Zero;
        _errorIconOwned = errorBrand != IntPtr.Zero;
        _warningIcon = _warningIconOwned ? warningBrand : LoadIconW(IntPtr.Zero, (IntPtr)IdiWarning);
        _errorIcon = _errorIconOwned ? errorBrand : LoadIconW(IntPtr.Zero, (IntPtr)IdiError);

        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
        _windowProc = WndProc;
        IntPtr callback = Marshal.GetFunctionPointerForDelegate(_windowProc);
        _originalWndProc = SetWindowLongPtrW(_window, GwlpWndProc, callback);

        var data = CreateData("Spankyho Fan Agent • startuje…", FanTrayState.Ok);
        _added = Shell_NotifyIconW(NimAdd, ref data);
        if (_added)
        {
            data.uTimeoutOrVersion = NotifyIconVersion4;
            _ = Shell_NotifyIconW(NimSetVersion, ref data);
        }
        else
        {
            // Explorer can be starting when the scheduled Fan Agent launches.
            // An initial failure must not permanently disable all tray retries.
            _shellRecoveryPending = true;
            _lastShellFailureUtc = DateTime.UtcNow;
        }
    }


}
