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

    private static Thread RunOwnedWindowWorkerPhase(ManualResetEventSlim ready, nint[] hwndHolder, uint[] threadHolder, Exception?[] faultHolder)
    {
        return new Thread(() =>
        {
            try
            {
                threadHolder[0] = GetCurrentThreadId();
                // HWND_MESSAGE: this invisible STATIC-class child is never
                // foreground, cannot receive keyboard/mouse interaction.
                hwndHolder[0] = CreateWindowExW(
                    0, "STATIC", "SpankyOptimizerOwnedSmoke", 0,
                    0, 0, 0, 0, new nint(-3), 0, 0, 0);
                if (hwndHolder[0] == 0)
                    throw new InvalidOperationException(
                        "Owned message-only HWND was not created (Win32=" +
                        Marshal.GetLastWin32Error() + ")");
                ready.Set();
                while (true)
                {
                    int result = GetMessageW(out var message, 0, 0, 0);
                    if (result <= 0)
                    {
                        if (result < 0)
                            throw new InvalidOperationException("Owned HWND message pump failed.");
                        break;
                    }
                    TranslateMessage(ref message);
                    DispatchMessageW(ref message);
                }
            }
            catch (Exception error)
            {
                faultHolder[0] = error;
                ready.Set();
            }
            finally
            {
                if (hwndHolder[0] != 0)
                    DestroyWindow(hwndHolder[0]);
            }
        }) { IsBackground = true, Name = "Optimizer-Owned-Hwnd-Smoke" };
    }

    private static string RunOwnedWindowProbePhase(Process testProcess, long beforeCpu, long beforeWorkingSet, int beforeHandles, int beforeThreads, long beforeAlloc, nint ownHwnd)
    {
        string resultText;
            double min = double.MaxValue, max = 0, total = 0;
            for (int i = 0; i < ProbeCount; i++)
            {
                long started = Stopwatch.GetTimestamp();
                nint ok = SendMessageTimeoutW(ownHwnd, WmNull, 0, 0,
                    SmtoBlock | SmtoAbortIfHung,
                    AiForegroundWindowResponsePolicy.NativeTimeoutMs, out _);
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (ok == 0 || ms > AiForegroundWindowResponsePolicy.NativeTimeoutMs)
                    throw new InvalidOperationException(
                        "Owned WM_NULL window failed bounded native roundtrip.");
                min = Math.Min(min, ms);
                max = Math.Max(max, ms);
                total += ms;
            }
            testProcess.Refresh();
            double cpuMs = TimeSpan.FromTicks(
                Math.Max(0, testProcess.TotalProcessorTime.Ticks - beforeCpu))
                .TotalMilliseconds;
            long workingSetDeltaKiB = (testProcess.WorkingSet64 - beforeWorkingSet) / 1024;
            int handleDelta = testProcess.HandleCount - beforeHandles;
            int threadDelta = testProcess.Threads.Count - beforeThreads;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            resultText = "AI_FOREGROUND_NATIVE_OWN_WINDOW_SMOKE_OK " +
                $"ownedWindowOnly=true samples={ProbeCount} " +
                $"minMs={min:0.###} avgMs={total / ProbeCount:0.###} " +
                $"maxMs={max:0.###} testProcessCpuMs={cpuMs:0.###} " +
                $"testThreadAllocB={allocated} testWorkingSetDeltaKiB={workingSetDeltaKiB} " +
                $"testHandleDelta={handleDelta} testThreadDelta={threadDelta} boundedTimeoutMs=" +
                AiForegroundWindowResponsePolicy.NativeTimeoutMs +
                " noUserWindowMessages=true noSettingsWrites=true";
        return resultText;
    }
}

