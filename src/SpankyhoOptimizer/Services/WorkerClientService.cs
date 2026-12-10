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
    private static int _ipcCleanupDone;

    public static Task<T> RunAsync<T>(string action, string? arg = null, TimeSpan? timeout = null, CancellationToken token = default) =>
        RunCoreAsync<T>(action, arg, timeout, token, null, null);

    private static void CleanupStaleIpc(string dir)
    {
        if (Interlocked.Exchange(ref _ipcCleanupDone, 1) != 0) return;
        try
        {
            if (!Directory.Exists(dir)) return;
            // Do not delete through a redirected IPC root (junction/symlink).
            WorkerIpcSecurity.RequireSafeRoot(dir);
            DateTime cutoff = DateTime.UtcNow - TimeSpan.FromDays(1);
            var files = Directory.EnumerateFiles(dir, "*.json")
                .Select(path => new FileInfo(path))
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .ToArray();

            for (int i = 0; i < files.Length; i++)
            {
                bool expired = files[i].LastWriteTimeUtc < cutoff;
                bool overCount = i >= 64;
                if (!expired && !overCount) continue;
                try { files[i].Delete(); } catch { }
            }
        }
        catch (Exception ex) { LogService.Error("worker-ipc", "Stale IPC cleanup failed", ex); }
    }

    public static Task<T> RunStreamingAsync<T>(string action, string? arg, TimeSpan? timeout, CancellationToken token,
        Action<string>? onStdOut, Action<string>? onStdErr) =>
        RunCoreAsync<T>(action, arg, timeout, token, onStdOut, onStdErr);

    private static async Task<T> RunCoreAsync<T>(string action, string? arg, TimeSpan? timeout, CancellationToken token,
        Action<string>? onStdOut, Action<string>? onStdErr)
    {
        return await RunCoreAsyncPhase<T>(action, arg, timeout, token, onStdOut, onStdErr);
    }

    // Only the failure envelope declares this name, so any acknowledgement type
    // parses to a null verdict instead of an error.
    private static string? TryReadWorkerError(string json)
    {
        if (json.Length == 0 || json[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(nameof(WorkerFailure.WorkerError), out var error) ||
                error.ValueKind != JsonValueKind.String)
                return null;
            string? message = error.GetString();
            return string.IsNullOrWhiteSpace(message) ? "dělník nenahlásil důvod." : message;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void RunIpcCleanupSmoke()
    {
        string dir = WorkerIpcSecurity.Root;
        Directory.CreateDirectory(dir);
        string stale = Path.Combine(dir, "smoke-stale-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(stale, "{}");
            File.SetLastWriteTimeUtc(stale, DateTime.UtcNow - TimeSpan.FromDays(2));
            Interlocked.Exchange(ref _ipcCleanupDone, 0);
            CleanupStaleIpc(dir);
            if (File.Exists(stale))
                throw new InvalidOperationException("Stale worker IPC file was not pruned.");
            LogService.Info("worker-ipc", "WORKER_IPC_CLEANUP_SMOKE_OK");
        }
        finally
        {
            try { if (File.Exists(stale)) File.Delete(stale); } catch { }
        }
    }

    private static string Escape(string value)
    {
        if (value.IndexOf('\\') < 0) return value.Replace("\"", "\\\"");
        // Argument parsing collapses a backslash run only next to a quote, so a
        // payload value ending in a path separator would otherwise swallow its
        // own closing quote and arrive as truncated, invalid JSON.
        var builder = new StringBuilder(value.Length + 8);
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
            }
            else
            {
                builder.Append('\\', backslashes);
                builder.Append(c);
            }
            backslashes = 0;
        }
        builder.Append('\\', backslashes * 2);
        return builder.ToString();
    }
}
