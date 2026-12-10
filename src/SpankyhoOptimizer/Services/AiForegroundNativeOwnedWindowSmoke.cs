using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Isolated, non-visible *owned* HWND native ping smoke. Never activates or
/// sends messages to the user's browser, game, taskbar or desktop windows.
/// Only used by the explicitly invoked UI smoke harness, not on FanAgent ticks.
/// </summary>
internal static partial class AiForegroundNativeOwnedWindowSmoke
{
    private const uint WmNull = 0;
    private const uint WmQuit = 0x12;
    private const uint SmtoBlock = 1;
    private const uint SmtoAbortIfHung = 2;
    private const int ProbeCount = 8;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { internal int X; internal int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        internal nint Hwnd;
        internal uint Message;
        internal nuint WParam;
        internal nint LParam;
        internal uint Time;
        internal Point Position;
        internal uint Private;
    }

    internal static string RunFunctionalSmoke()
    {
        if (!OperatingSystem.IsWindows())
            return "AI_FOREGROUND_NATIVE_OWN_WINDOW_SMOKE_SKIP nonWindows=true";
        using var ready = new ManualResetEventSlim(false);
        var hwndHolder = new nint[1];
        var threadHolder = new uint[1];
        var faultHolder = new Exception?[1];
        Thread gui = RunOwnedWindowWorkerPhase(ready, hwndHolder, threadHolder, faultHolder);
        using Process testProcess = Process.GetCurrentProcess();
        testProcess.Refresh();
        long beforeCpu = testProcess.TotalProcessorTime.Ticks;
        long beforeWorkingSet = testProcess.WorkingSet64;
        int beforeHandles = testProcess.HandleCount;
        int beforeThreads = testProcess.Threads.Count;
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        string resultText = string.Empty;
        bool joined = true;
        try
        {
            gui.Start();
            if (!ready.Wait(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Owned native HWND creation timed out.");
            if (faultHolder[0] is not null)
                throw new InvalidOperationException("Owned window smoke thread failed.", faultHolder[0]);
            if (hwndHolder[0] == 0 || threadHolder[0] == 0)
                throw new InvalidOperationException("Owned window identity unavailable.");
            _ = GetWindowThreadProcessId(hwndHolder[0], out uint pid);
            if (pid != Environment.ProcessId || GetForegroundWindow() == hwndHolder[0])
                throw new InvalidOperationException("Smoke HWND is not an isolated owned window.");
            resultText = RunOwnedWindowProbePhase(testProcess, beforeCpu, beforeWorkingSet, beforeHandles, beforeThreads, beforeAlloc, hwndHolder[0]);
        }
        finally
        {
            if (threadHolder[0] != 0)
                PostThreadMessageW(threadHolder[0], WmQuit, 0, 0);
            if (gui.IsAlive)
                joined = gui.Join(TimeSpan.FromSeconds(3));
        }
        if (!joined)
            throw new InvalidOperationException(
                "Owned GUI smoke worker did not stop after WM_QUIT.");
        return resultText;
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu,
        nint instance, nint param);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    private static extern int GetMessageW(out NativeMessage msg, nint hwnd, uint min, uint max);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessageW(ref NativeMessage message);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint hwnd);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(
        nint hwnd, uint msg, nint wParam, nint lParam, uint flags,
        uint timeoutMs, out nint result);
}
