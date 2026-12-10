using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ProcessRunner
{
    public static bool StartDetached(
        string file,
        string arguments = "",
        bool useShellExecute = true,
        string? verb = null,
        string? workingDirectory = null)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = file,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = useShellExecute,
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                    ? (Path.IsPathRooted(file) ? Path.GetDirectoryName(file) ?? AppContext.BaseDirectory : AppContext.BaseDirectory)
                    : workingDirectory
            };

            if (!string.IsNullOrWhiteSpace(verb))
                startInfo.Verb = verb;

            using Process? started = Process.Start(startInfo);
            // ShellExecute can hand a URL/document to an existing application
            // without returning a new process handle. Failure still throws.
            return started != null || useShellExecute;
        }
        catch (Exception ex)
        {
            LogService.Error("process", $"DETACHED START FAIL file={Path.GetFileName(file)}", ex);
            return false;
        }
    }

    public static async Task<ProcessResult> StartShellAndWaitAsync(
        string file,
        string arguments,
        string? verb = null,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TimeSpan effectiveTimeout = timeout ?? TimeSpan.FromMinutes(5);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(effectiveTimeout);
        var startInfo = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(file) ?? AppContext.BaseDirectory
        };
        if (!string.IsNullOrWhiteSpace(verb))
            startInfo.Verb = verb;

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Proces {file} se nepodařilo spustit.");
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            try
            {
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
            }
            catch { }
            if (!cancellationToken.IsCancellationRequested)
                throw new TimeoutException($"{file} překročil timeout {effectiveTimeout.TotalSeconds:0}s.");
            throw;
        }
        return new ProcessResult(process.ExitCode, string.Empty, string.Empty);
    }

    // Keep the pre-environmentVariables signature for callers compiled against earlier releases.
    public static Task<ProcessResult> RunAsync(string file, string arguments, TimeSpan? timeout,
        CancellationToken cancellationToken, bool logNonZeroExitAsError, string caller) =>
        RunAsync(file, arguments, timeout, cancellationToken, logNonZeroExitAsError, caller, null);

    public static async Task<ProcessResult> RunAsync(string file, string arguments, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, bool logNonZeroExitAsError = true,
        [CallerMemberName] string caller = "", IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        return await RunStreamingAsync(file, arguments, timeout, cancellationToken,
            line => AppendBounded(stdout, line, MaxStdOutChars),
            line => AppendBounded(stderr, line, MaxStdErrChars), stdout, stderr, logNonZeroExitAsError, caller, environmentVariables).ConfigureAwait(false);
    }

    public static async Task<ProcessResult> RunStreamingAsync(string file, string arguments, TimeSpan? timeout,
        CancellationToken cancellationToken, Action<string>? onStdOut, Action<string>? onStdErr,
        [CallerMemberName] string caller = "")
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        return await RunStreamingAsync(file, arguments, timeout, cancellationToken,
            line => { AppendBounded(stdout, line, MaxStdOutChars); SafeInvokeCallback(onStdOut, line, "stdout"); },
            line => { AppendBounded(stderr, line, MaxStdErrChars); SafeInvokeCallback(onStdErr, line, "stderr"); }, stdout, stderr, logNonZeroExitAsError: true, caller).ConfigureAwait(false);
    }

    private static void SafeInvokeCallback(Action<string>? callback, string line, string stream)
    {
        if (callback == null) return;
        try { callback(line); }
        catch (Exception ex) { LogService.Error("process", $"Streaming {stream} callback failed", ex); }
    }


    public static void Open(string target)
    {
        using var started = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        if (started == null) throw new InvalidOperationException($"Nelze otevřít: {target}");
    }
}
