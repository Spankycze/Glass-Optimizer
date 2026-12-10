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

    private static async Task<ProcessResult> RunStreamingCoreAsync(
        string file, string arguments, TimeSpan? timeout, CancellationToken cancellationToken,
        CancellationTokenSource linked, Action<string> onStdOut, Action<string> onStdErr,
        StringBuilder stdout, StringBuilder stderr, bool logNonZeroExitAsError, string caller,
        IReadOnlyDictionary<string, string?>? environmentVariables)
    {
        var (process, processExited, stdoutClosed, stderrClosed, started, activity, resolvedFile) = RunStreamingSetupPhase(file, arguments, onStdOut, onStdErr, stdout, stderr, caller, environmentVariables);
        using var activityOwner = activity;
        using var processOwner = process;
        await RunStreamingWaitPhaseAsync(process, processExited, stdoutClosed, stderrClosed, linked, cancellationToken, timeout, file);
        return await RunStreamingFinishPhaseAsync(process, started, activity, stdout, stderr, logNonZeroExitAsError, caller, resolvedFile, file);
    }
}

