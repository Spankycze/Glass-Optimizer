using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer.ViewModels;

public sealed partial class StartupRowViewModel : INotifyPropertyChanged
{

    internal static string RunOrphanPathReadOnlyBenchmarkPhase()
    {
        const int rowCount = 64, frames = 120;
        string existing = typeof(StartupRowViewModel).Assembly.Location;
        string missingRoot = Path.Combine(Path.GetTempPath(), "SpankyNonexistentStartupProbe");
        var rows = new StartupRowViewModel[rowCount];
        for (int i = 0; i < rowCount; i++)
        {
            string path = (i & 1) == 0 ? existing :
                Path.Combine(missingRoot, $"missing-{i}.exe");
            var entry = new StartupEntry($"smoke-{i}", $"Smoke {i}", path,
                Microsoft.Win32.RegistryHive.CurrentUser, string.Empty, true, "Smoke", path);
            rows[i] = new StartupRowViewModel(entry, null, static (_, _) => { });
        }
        for (int i = 0; i < rowCount; i++) _ = rows[i].Subtitle; // JIT and file-system warm
        long allocatedStart = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int missing = 0;
        for (int frame = 0; frame < frames; frame++)
            foreach (var row in rows)
                if (row.IsOrphaned && row.Subtitle.Contains("CHYBÍ SOUBOR", StringComparison.Ordinal))
                    missing++;
        sw.Stop();
        if (missing != 32 * frames)
            throw new InvalidOperationException($"Startup orphan detection benchmark mismatch: {missing}.");

        var initial = rows[0].Source;
        if (rows[0].IsOrphaned)
            throw new InvalidOperationException("Existing startup executable was treated as missing.");
        rows[0].Confirm(initial with { FilePath = Path.Combine(missingRoot, "moved.exe") });
        if (!rows[0].IsOrphaned)
            throw new InvalidOperationException("Startup row toggle did not invalidate file probe.");
        rows[0].Confirm(initial);
        if (rows[0].IsOrphaned)
            throw new InvalidOperationException("Startup row toggle did not restore file probe.");

        return $"STARTUP_ROW_ORPHAN_BENCH_OK rows={rowCount} frames={frames} " +
            $"wallMs={sw.Elapsed.TotalMilliseconds:F2} " +
            $"allocatedBytes={GC.GetAllocatedBytesForCurrentThread() - allocatedStart} " +
            $"orphanCount={missing} testOnly=true";
    }
}

