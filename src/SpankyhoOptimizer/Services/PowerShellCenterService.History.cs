using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private static int _historyCleanupRunning;

    // Fast repeated profile edits should not queue multiple expensive history scans.
    private static void ScheduleHistoryCleanupOnce()
    {
        if (Interlocked.CompareExchange(ref _historyCleanupRunning, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            try { NormalizePowerShellHistory(); }
            finally { Volatile.Write(ref _historyCleanupRunning, 0); }
        });
    }

    private static void NormalizePowerShellHistory()
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "PowerShell", "PSReadLine", "ConsoleHost_history.txt");
            _ = CompactHistoryFile(path, 2 * 1024 * 1024);
        }
        catch (Exception ex)
        {
            LogService.Info("powershell", "PowerShell history cleanup skipped: " + ex.Message);
        }
    }

    // Streaming last-N ring (not File.ReadAllLines): memory consumption is
    // independent of total history length. Replace the file atomically and
    // only if PSReadLine has not appended new commands during compaction.
    internal static int CompactHistoryFile(string path, long minimumBytes = 2 * 1024 * 1024)
    {
        if (!File.Exists(path)) return 0;
        var before = new FileInfo(path);
        if (before.Length < minimumBytes || before.Length > 512L * 1024 * 1024) return 0;
        long length = before.Length;
        DateTime timestamp = before.LastWriteTimeUtc;
        const int keep = 10000;
        var recent = new Queue<string>(keep);
        foreach (string line in File.ReadLines(path))
        {
            if (recent.Count == keep) recent.Dequeue();
            recent.Enqueue(line);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var compact = new List<string>(keep);
        foreach (string line in recent.Reverse())
        {
            if (string.IsNullOrWhiteSpace(line) || !seen.Add(line)) continue;
            compact.Add(line);
        }
        compact.Reverse();

        // Never rewrite a file modified while being read; PSReadLine may be
        // appending from a running shell and its new commands must survive.
        var current = new FileInfo(path);
        if (current.Length != length || current.LastWriteTimeUtc != timestamp) return 0;
        string temporary = path + ".spanky-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // WriteAllLines equivalent: Environment.NewLine between entries,
            // UTF-8 without BOM, but durable before the rename below.
            AtomicFileService.WriteDurableTemp(temporary,
                string.Join(Environment.NewLine, compact));
            current.Refresh();
            if (current.Length != length || current.LastWriteTimeUtc != timestamp) return 0;
            File.Move(temporary, path, overwrite: true);
            return compact.Count;
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }
}
