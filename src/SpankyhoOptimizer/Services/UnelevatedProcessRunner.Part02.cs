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
    private static async Task<ProcessResult> RunCommandAsync(string command, string log, TimeSpan timeout,
        CancellationToken token, Action<string>? onOutput)
    {
        string cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        string commandLine = $"\"{cmdExe}\" /d /s /c \"{command}\"";
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (RustNativeCore.TryLaunchUnelevatedCmd(
            cmdExe, commandLine, userProfile,
            out nint nativeHandle, out uint nativePid, out int nativeError))
        {
            if (nativeHandle == IntPtr.Zero)
            {
                if (nativeError == 1168)
                    throw new InvalidOperationException("Explorer.exe běžného uživatele nebyl nalezen.");
                throw new InvalidOperationException($"CreateProcessWithTokenW selhal: {nativeError}.");
            }
            var nativePi = new PROCESS_INFORMATION
            {
                hProcess = nativeHandle,
                hThread = IntPtr.Zero,
                dwProcessId = nativePid,
                dwThreadId = 0
            };
            return await WaitForProcessAsync(nativePi, log, timeout, token, onOutput).ConfigureAwait(false);
        }

        // Acquire the token while every explorer Process wrapper is still alive;
        // close all wrappers before launching the child process.
        return await RunCommandAsyncPhase(log, timeout, token, onOutput, cmdExe, commandLine, userProfile);
    }

    private static async Task<ProcessResult> WaitForProcessAsync(PROCESS_INFORMATION pi, string log, TimeSpan timeout,
        CancellationToken token, Action<string>? onOutput)
    {
        return await WaitForProcessAsyncPhase(pi, log, timeout, token, onOutput);
    }

    private static void StopProcessTree(PROCESS_INFORMATION pi, uint exitCode)
    {
        try
        {
            using var process = Process.GetProcessById(unchecked((int)pi.dwProcessId));
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch { }
        // Retain the native handle fallback for access failures or process-exit races.
        try { TerminateProcess(pi.hProcess, exitCode); } catch { }
        uint wait = WaitForSingleObject(pi.hProcess, 2000);
        if (wait != WAIT_OBJECT_0 && wait != WAIT_TIMEOUT)
            LogService.Error("process", $"WaitForSingleObject failed after process termination: code=0x{wait:X8}.");
    }

    private static void ReadNewLines(LogTail tail, StringBuilder pending, StringBuilder output,
        Action<string>? onOutput, bool includePartial = false)
    {
        tail.AppendNewText(pending);
        DrainLines(pending, output, onOutput, includePartial);
    }

    // A trailing lone '\r' stays pending until the next read decides whether it
    // was the first half of a CRLF, which is exactly how one whole-file split
    // would have treated it.
    private static void DrainLines(StringBuilder pending, StringBuilder output,
        Action<string>? onOutput, bool includePartial)
    {
        int start = 0;
        while (start < pending.Length)
        {
            int terminator = -1;
            int terminatorLength = 0;
            for (int i = start; i < pending.Length; i++)
            {
                char current = pending[i];
                if (current == '\n')
                {
                    terminator = i;
                    terminatorLength = 1;
                    break;
                }
                if (current != '\r') continue;
                if (i == pending.Length - 1 && !includePartial) break;
                bool paired = i + 1 < pending.Length && pending[i + 1] == '\n';
                terminator = i;
                terminatorLength = paired ? 2 : 1;
                break;
            }
            if (terminator < 0) break;
            EmitLine(pending, start, terminator - start, output, onOutput);
            start = terminator + terminatorLength;
        }
        DrainLinesPhase(pending, output, onOutput, includePartial, start);
    }

    private static void EmitLine(StringBuilder source, int start, int length,
        StringBuilder output, Action<string>? onOutput)
    {
        string line = source.ToString(start, length);
        output.AppendLine(line);
        try { onOutput?.Invoke(line); } catch { }
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existingToken, uint desiredAccess, IntPtr tokenAttributes,
        int impersonationLevel, int tokenType, out IntPtr newToken);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? applicationName,
        string commandLine, uint creationFlags, IntPtr environment, string? currentDirectory,
        ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);
}
