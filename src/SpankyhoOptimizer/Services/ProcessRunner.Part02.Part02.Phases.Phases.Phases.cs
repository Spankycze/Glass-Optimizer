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

    private static async Task<ProcessResult> RunStreamingFinishPhaseAsyncPhase(
        Process process, Stopwatch started, Activity? activity,
        StringBuilder stdout, StringBuilder stderr, bool logNonZeroExitAsError, string caller, string resolvedFile, string file)
    {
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
}

