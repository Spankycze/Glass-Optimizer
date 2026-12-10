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
            return await RunStreamingCoreAsync(file, arguments, timeout, cancellationToken, linked, onStdOut, onStdErr, stdout, stderr, logNonZeroExitAsError, caller, environmentVariables);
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
