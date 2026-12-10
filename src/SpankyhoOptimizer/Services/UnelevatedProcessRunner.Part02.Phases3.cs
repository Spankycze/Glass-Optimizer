using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class UnelevatedProcessRunner
{

    private static async Task<ProcessResult> WaitForProcessAsyncPhase(PROCESS_INFORMATION pi, string log, TimeSpan timeout,
        CancellationToken token, Action<string>? onOutput)
    {
        var output = new StringBuilder();
        var pending = new StringBuilder();
        using var tail = new LogTail();
        var started = Stopwatch.StartNew();
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (started.Elapsed > timeout)
                {
                    StopProcessTree(pi, 1460);
                    throw new TimeoutException($"Proces běžného uživatele překročil timeout {timeout.TotalSeconds:0}s.");
                }

                tail.TryOpen(log);
                ReadNewLines(tail, pending, output, onOutput);
                uint wait = WaitForSingleObject(pi.hProcess, 180);
                if (wait == WAIT_OBJECT_0) break;
                if (wait != WAIT_TIMEOUT) throw new InvalidOperationException($"WaitForSingleObject selhal: {Marshal.GetLastWin32Error()}.");
                await Task.Delay(80, token).ConfigureAwait(false);
            }
            tail.TryOpen(log);
            ReadNewLines(tail, pending, output, onOutput, includePartial: true);
            if (!GetExitCodeProcess(pi.hProcess, out uint exit)) exit = 1;
            return new ProcessResult(unchecked((int)exit), output.ToString(), string.Empty);
        }
        catch (OperationCanceledException)
        {
            StopProcessTree(pi, 1223);
            throw;
        }
        finally
        {
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
        }
    }
}

