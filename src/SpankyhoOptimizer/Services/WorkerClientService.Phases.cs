using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerClientService
{

    private static async Task<T> RunCoreAsyncPhase<T>(string action, string? arg, TimeSpan? timeout, CancellationToken token,
        Action<string>? onStdOut, Action<string>? onStdErr)
    {
        DateTimeOffset requestStartedUtc = DateTimeOffset.UtcNow;
        string exe = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.exe");
        string dir = WorkerIpcSecurity.Root;
        Directory.CreateDirectory(dir);
        CleanupStaleIpc(dir);
        string output = WorkerIpcSecurity.CreateOutputPath();
        string args = $"--worker \"{Escape(action)}\" --worker-out \"{Escape(output)}\"";
        if (!string.IsNullOrWhiteSpace(arg)) args += $" --worker-arg \"{Escape(arg)}\"";
        try
        {
            TimeSpan effectiveTimeout = timeout ?? TimeSpan.FromSeconds(60);
            bool elevate = WorkerPrivilegePolicy.RequiresElevation(action) && !WorkerPrivilegePolicy.IsAdministrator();
            ProcessResult result;
            if (elevate)
            {
                LogService.Info("worker-ipc", $"ELEVATED_WORKER_START action={action}");
                result = await ElevatedWorkerProcessService.RunAsync(exe, args, effectiveTimeout, token).ConfigureAwait(false);
            }
            else
            {
                result = onStdOut == null && onStdErr == null
                    ? await ProcessRunner.RunAsync(exe, args, effectiveTimeout, token).ConfigureAwait(false)
                    : await ProcessRunner.RunStreamingAsync(exe, args, effectiveTimeout, token, onStdOut, onStdErr).ConfigureAwait(false);
            }
            bool answered = File.Exists(output);
            string json = answered
                ? await File.ReadAllTextAsync(output, token).ConfigureAwait(false)
                : string.Empty;
            string? workerError = answered ? TryReadWorkerError(json) : null;
            if (!result.Success || workerError != null)
            {
                // An elevated worker has no redirected streams, so the envelope it
                // wrote before exiting is the only reason the caller can report.
                string reason = workerError ?? (result.StdErr + result.StdOut).Trim();
                throw new InvalidOperationException(
                    $"Worker {action} selhal: {(reason.Length == 0 ? $"kód {result.ExitCode}" : reason)}");
            }
            if (!answered) throw new InvalidDataException($"Worker {action} nevytvořil odpověď.");
            var value = JsonSerializer.Deserialize<T>(json) ?? throw new InvalidDataException($"Worker {action} vrátil neplatná data.");
            WorkerHealthService.Success(action, requestStartedUtc);
            return value;
        }
        catch (Exception ex)
        {
            WorkerHealthService.Failure(action, ex);
            throw;
        }
        finally
        {
            try { if (File.Exists(output)) File.Delete(output); } catch { }
        }
    }
}

