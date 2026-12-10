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
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
}
