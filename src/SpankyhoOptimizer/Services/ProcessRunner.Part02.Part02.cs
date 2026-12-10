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
    private static async Task<ProcessResult> RunStreamingAsync(string file, string arguments, TimeSpan? timeout,
        CancellationToken cancellationToken, Action<string> onStdOut, Action<string> onStdErr,
        StringBuilder stdout, StringBuilder stderr, bool logNonZeroExitAsError, string caller,
        IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        // The timeout budget starts before queue admission, not after it.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout.HasValue) linked.CancelAfter(timeout.Value);
        try
        {
            await FaultInjectionService.InjectAsync("process.run", linked.Token).ConfigureAwait(false);
            await ProcessGate.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            RustNativeCore.TryClassifyProcessCancellation(
                cancellationToken.IsCancellationRequested, timeout.HasValue, linked.IsCancellationRequested, isQueueStage: true, out bool queueTimeout)
                ? queueTimeout
                : !cancellationToken.IsCancellationRequested && timeout.HasValue && linked.IsCancellationRequested)
        {
            throw new TimeoutException($"{file} překročil timeout {timeout!.Value.TotalSeconds:0}s (včetně fronty).");
        }

        try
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
            using var process = new Process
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

            using var activity = DiagnosticsTelemetry.Start("process.run",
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
                throw;
            }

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

            started.Stop();
            int exitCode = process.ExitCode;
            activity?.SetTag("exit.code", exitCode);
            DiagnosticsTelemetry.RecordDuration("process.run", started.Elapsed.TotalMilliseconds,
                ("file", Path.GetFileName(resolvedFile)), ("caller", caller), ("exit", exitCode));
            if (RustNativeCore.TryClassifyProcessExit(
                    exitCode, started.Elapsed.Ticks, logNonZeroExitAsError, stderr.Length, stdout.Length,
                    out int exitClass, out byte detailSource, out int detailMaxChars))
            {
                if (exitClass == RustNativeCore.ProcExitClassError)
                {
                    string detail = detailSource == RustNativeCore.ProcDetailSourceStdErr ? stderr.ToString() : stdout.ToString();
                    if (detailMaxChars > 0 && detail.Length > detailMaxChars) detail = detail[..detailMaxChars];
                    LogService.Error("process", $"EXIT file={Path.GetFileName(file)} code={exitCode} ms={started.ElapsedMilliseconds} detail={detail.Trim()}");
                }
                else if (exitClass == RustNativeCore.ProcExitClassSlow)
                {
                    LogService.Info("process", $"SLOW file={Path.GetFileName(file)} ms={started.ElapsedMilliseconds}");
                }
            }
            else if (exitCode != 0 && logNonZeroExitAsError)
            {
                string detail = stderr.Length > 0 ? stderr.ToString() : stdout.ToString();
                if (detail.Length > 1200) detail = detail[..1200];
                LogService.Error("process", $"EXIT file={Path.GetFileName(file)} code={exitCode} ms={started.ElapsedMilliseconds} detail={detail.Trim()}");
            }
            else if (started.Elapsed > TimeSpan.FromSeconds(2))
            {
                LogService.Info("process", $"SLOW file={Path.GetFileName(file)} ms={started.ElapsedMilliseconds}");
            }

            string stdoutText = stdout.ToString();
            string stderrText = stderr.ToString();
            if (TelemetryEnabled())
            {
                int stdoutBytes = Encoding.UTF8.GetByteCount(stdoutText);
                int stderrBytes = Encoding.UTF8.GetByteCount(stderrText);
                string telemetryLine =
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} PROCESS_TELEMETRY file={Path.GetFileName(resolvedFile)} caller={caller} ms={started.ElapsedMilliseconds} exit={exitCode} stdoutBytes={stdoutBytes} stderrBytes={stderrBytes}{Environment.NewLine}";
                try
                {
                    Directory.CreateDirectory(LogService.Root);
                    await TelemetryWriteGate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await File.AppendAllTextAsync(
                            Path.Combine(LogService.Root, "process-telemetry.log"),
                            telemetryLine,
                            Encoding.UTF8).ConfigureAwait(false);
                    }
                    finally
                    {
                        TelemetryWriteGate.Release();
                    }
                }
                catch { }
            }

            return new ProcessResult(exitCode, stdoutText, stderrText);
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    private static async Task DrainRedirectedStreamsAsync(Task stdoutClosed, Task stderrClosed)
    {
        using var drainCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await Task.WhenAll(stdoutClosed, stderrClosed).WaitAsync(drainCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LogService.Info("process", "Redirected stream drain timed out after process exit.");
        }
    }

    private static void TryKillTree(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
    }
}
