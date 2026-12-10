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

    private static (Process Process, TaskCompletionSource<object?> ProcessExited, TaskCompletionSource<object?> StdoutClosed, TaskCompletionSource<object?> StderrClosed, Stopwatch Started, Activity? Activity, string ResolvedFile) RunStreamingSetupPhase(
        string file, string arguments, Action<string> onStdOut, Action<string> onStdErr,
        StringBuilder stdout, StringBuilder stderr, string caller,
        IReadOnlyDictionary<string, string?>? environmentVariables)
    {
        string resolvedFile = ResolveExecutable(file);
        // Uses the same timeout token that admitted this process slot.

        string hardenedArguments = HardenArguments(resolvedFile, arguments);

        var startInfo = new ProcessStartInfo
        {
                FileName = resolvedFile,
                Arguments = hardenedArguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.IsPathRooted(resolvedFile) ? (Path.GetDirectoryName(resolvedFile) ?? AppContext.BaseDirectory) : AppContext.BaseDirectory
        };
        bool isTrustedTool = RustNativeCore.TryIsTrustedWindowsTool(file, extractBasename: true, out bool nativeTrusted)
            ? nativeTrusted
            : TrustedWindowsTools.Contains(Path.GetFileName(file));
        if (isTrustedTool)
            HardenEnvironment(startInfo);
        if (environmentVariables != null)
            foreach (var pair in environmentVariables) startInfo.Environment[pair.Key] = pair.Value;
        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        var processExited = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => processExited.TrySetResult(null);
        var stdoutClosed = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrClosed = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null) onStdOut(e.Data);
            else stdoutClosed.TrySetResult(null);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null) onStdErr(e.Data);
            else stderrClosed.TrySetResult(null);
        };

        var activity = DiagnosticsTelemetry.Start("process.run",
            ("file", Path.GetFileName(resolvedFile)), ("caller", caller));
        var started = Stopwatch.StartNew();
        try
        {
            if (!process.Start()) throw new InvalidOperationException($"Proces {file} se nepodařilo spustit.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            LogService.Error("process", $"START FAIL file={Path.GetFileName(file)}", ex);
                process.Dispose(); activity?.Dispose(); throw;
        }
        return (process, processExited, stdoutClosed, stderrClosed, started, activity, resolvedFile);
    }

    private static async Task RunStreamingWaitPhaseAsync(
        Process process, TaskCompletionSource<object?> processExited, TaskCompletionSource<object?> stdoutClosed, TaskCompletionSource<object?> stderrClosed,
        CancellationTokenSource linked, CancellationToken cancellationToken, TimeSpan? timeout, string file)
    {
        try
        {
            // WaitForExitAsync also awaits pipe EOF, which descendants can keep open.
            await processExited.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            await DrainRedirectedStreamsAsync(stdoutClosed.Task, stderrClosed.Task).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            try
            {
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
                await DrainRedirectedStreamsAsync(stdoutClosed.Task, stderrClosed.Task).ConfigureAwait(false);
            }
            catch { }

            bool execTimeout = RustNativeCore.TryClassifyProcessCancellation(
                cancellationToken.IsCancellationRequested, timeout.HasValue, linked.IsCancellationRequested, isQueueStage: false, out bool nativeExecTimeout)
                ? nativeExecTimeout
                : !cancellationToken.IsCancellationRequested && timeout.HasValue;
            if (execTimeout)
                throw new TimeoutException($"{file} překročil timeout {timeout!.Value.TotalSeconds:0}s.");
            throw;
        }
    }

    private static async Task<ProcessResult> RunStreamingFinishPhaseAsync(
        Process process, Stopwatch started, Activity? activity,
        StringBuilder stdout, StringBuilder stderr, bool logNonZeroExitAsError, string caller, string resolvedFile, string file)
    {
        return await RunStreamingFinishPhaseAsyncPhase(process, started, activity, stdout, stderr, logNonZeroExitAsError, caller, resolvedFile, file);
    }
}

