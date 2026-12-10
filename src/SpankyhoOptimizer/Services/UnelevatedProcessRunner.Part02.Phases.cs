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

    private static async Task<ProcessResult> RunCommandAsyncPhase(string log, TimeSpan timeout, CancellationToken token, Action<string>? onOutput, string cmdExe, string commandLine, string userProfile)
    {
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
}
