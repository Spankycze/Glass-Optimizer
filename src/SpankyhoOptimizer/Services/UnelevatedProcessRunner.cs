using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static class UnelevatedProcessRunner
{
    private const uint TOKEN_QUERY = 0x0008, TOKEN_DUPLICATE = 0x0002, TOKEN_ASSIGN_PRIMARY = 0x0001;
    private const uint MAXIMUM_ALLOWED = 0x02000000, CREATE_NO_WINDOW = 0x08000000, LOGON_WITH_PROFILE = 0x00000001;
    private const uint WAIT_OBJECT_0 = 0, WAIT_TIMEOUT = 0x102;

    public static async Task<ProcessResult> RunAsync(string file, string arguments, TimeSpan timeout,
        CancellationToken token, Action<string>? onOutput = null)
    {
        string log = Path.Combine(Path.GetTempPath(), $"spanky-user-{Guid.NewGuid():N}.log");
        try
        {
            string cmd = $"\"{file}\" {arguments} > \"{log}\" 2>&1";
            return await RunCommandAsync(cmd, log, timeout, token, onOutput).ConfigureAwait(false);
        }
        finally { try { File.Delete(log); } catch { } }
    }
    private static IntPtr OpenExplorerSessionToken()
    {
        int sessionId;
        using (Process current = Process.GetCurrentProcess())
            sessionId = current.SessionId;

        return ProcessSnapshotCleanup.Inspect(
            () => Process.GetProcessesByName("explorer"), explorers =>
            {
                foreach (Process explorer in explorers)
                {
                    int explorerSession;
                    try { explorerSession = explorer.SessionId; }
                    catch (InvalidOperationException) { continue; }
                    if (explorerSession != sessionId) continue;
                    if (!OpenProcessToken(explorer.Handle,
                            TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY,
                            out IntPtr sourceToken))
                        throw new InvalidOperationException($"OpenProcessToken selhal: {Marshal.GetLastWin32Error()}.");
                    return sourceToken;
                }
                throw new InvalidOperationException("Explorer.exe běžného uživatele nebyl nalezen.");
            });
    }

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
        IntPtr sourceToken = OpenExplorerSessionToken();
        try
        {
            if (!DuplicateTokenEx(sourceToken, MAXIMUM_ALLOWED, IntPtr.Zero, 2, 1, out IntPtr userToken))
                throw new InvalidOperationException($"DuplicateTokenEx selhal: {Marshal.GetLastWin32Error()}.");
            try
            {
                var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
                if (!CreateProcessWithTokenW(userToken, LOGON_WITH_PROFILE, cmdExe, commandLine,
                    CREATE_NO_WINDOW, IntPtr.Zero, userProfile, ref si, out PROCESS_INFORMATION pi))
                    throw new InvalidOperationException($"CreateProcessWithTokenW selhal: {Marshal.GetLastWin32Error()}.");
                return await WaitForProcessAsync(pi, log, timeout, token, onOutput).ConfigureAwait(false);
            }
            finally { CloseHandle(userToken); }
        }
        finally { CloseHandle(sourceToken); }
    }
    private static async Task<ProcessResult> WaitForProcessAsync(PROCESS_INFORMATION pi, string log, TimeSpan timeout,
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

    // The log only grows, so one stream positioned at the previous end replaces
    // re-reading the whole file on every poll. A reusable StreamReader is not an
    // option here: at end-of-stream it flushes its decoder, which would turn a
    // UTF-8 sequence the child process had not finished writing into replacement
    // characters. Reading raw bytes through one decoder kept for the whole run
    // leaves that sequence inside the decoder until the rest arrives.
    private sealed class LogTail : IDisposable
    {
        private const int ByteChunk = 8192;
        private readonly byte[] _bytes = new byte[ByteChunk];
        private readonly char[] _chars = new char[ByteChunk + 4];
        private FileStream? _stream;
        private Decoder _decoder = Encoding.UTF8.GetDecoder();
        private bool _startOfStream = true;

        internal void TryOpen(string log)
        {
            if (_stream is not null) return;
            try
            {
                _stream = new FileStream(log, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException)
            {
                // The redirect has not created the file yet, or the writer is
                // momentarily exclusive. The next poll asks again.
            }
        }

        internal void AppendNewText(StringBuilder pending)
        {
            if (_stream is null) return;
            try
            {
                while (true)
                {
                    int read = _stream.Read(_bytes, 0, ByteChunk);
                    if (read <= 0) break;
                    int written = _decoder.GetChars(_bytes, 0, read, _chars, 0, flush: false);
                    if (written <= 0) continue;
                    int offset = 0;
                    if (_startOfStream)
                    {
                        _startOfStream = false;
                        // StreamReader stripped a UTF-8 preamble for the old
                        // whole-file read, so drop the same character here.
                        if (_chars[0] == '\uFEFF') offset = 1;
                    }
                    if (written > offset) pending.Append(_chars, offset, written - offset);
                }
            }
            catch (IOException) { }
        }

        public void Dispose()
        {
            _stream?.Dispose();
            _stream = null;
        }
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
        pending.Remove(0, start);

        if (!includePartial || pending.Length == 0) return;
        EmitLine(pending, 0, pending.Length, output, onOutput);
        pending.Clear();
    }

    private static void EmitLine(StringBuilder source, int start, int length,
        StringBuilder output, Action<string>? onOutput)
    {
        string line = source.ToString(start, length);
        output.AppendLine(line);
        try { onOutput?.Invoke(line); } catch { }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public uint dwProcessId, dwThreadId; }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existingToken, uint desiredAccess, IntPtr tokenAttributes,
        int impersonationLevel, int tokenType, out IntPtr newToken);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? applicationName,
        string commandLine, uint creationFlags, IntPtr environment, string? currentDirectory,
        ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
}
