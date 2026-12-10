using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInsightService
{

    private static (StartupEntry[] Rows, string[] Haystacks, int RowCount, int FingerprintIterations, int ImpactIterations) RunStartupBenchSetupPhase()
    {
        // Read-only synthetic inputs: the comparison reproduces the exact old
        // fingerprint contract and its impact classification, then benchmarks
        // both implementations on an identical 96-entry startup inventory.
        const int rowCount = 96, fingerprintIterations = 144, impactIterations = 1800;
        string existing = typeof(SystemInsightService).Assembly.Location;
        string missing = Path.Combine(Path.GetTempPath(),
            "SpankyStartupBenchMissing" + Guid.NewGuid().ToString("N"));
        var rows = new StartupEntry[rowCount];
        string[] haystacks = new string[rowCount];
        for (int i = 0; i < rows.Length; i++)
        {
            string? path = i % 4 == 0 ? existing :
                i % 4 == 1 ? Path.Combine(missing, $"notion-{i % 12}.exe") :
                i % 4 == 2 ? null : Path.Combine(missing, $"spotify-{i % 8}.exe");
            string name = i % 3 == 0 ? "Discord launcher" : i % 3 == 1 ? "Spotify music" : "Generic utility";
            bool enabled = i % 7 != 0;
            rows[i] = new StartupEntry($"item-{i}", name, $"\"{path}\" --start {i}",
                Microsoft.Win32.RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                enabled, "Publisher", path);
            haystacks[i] = (name + " " + rows[i].Command + " " + rows[i].Publisher).ToLowerInvariant();
        }
        static void Same(IReadOnlyList<StartupEntry> entries)
        {
            if (!string.Equals(LegacyStartupFingerprint(entries),
                    ComputeStartupInsightFingerprint(entries), StringComparison.Ordinal))
                throw new InvalidOperationException("Startup cache fingerprint changed across optimization.");
        }
        Same(rows);
        var changed = (StartupEntry[])rows.Clone();
        changed[0] = changed[0] with { Enabled = !changed[0].Enabled };
        Same(changed);
        if (ComputeStartupInsightFingerprint(rows) == ComputeStartupInsightFingerprint(changed))
            throw new InvalidOperationException("Startup cache did not notice an enabled-state change.");
        changed[0] = rows[0] with { Command = "different-command" };
        Same(changed);
        if (ComputeStartupInsightFingerprint(rows) == ComputeStartupInsightFingerprint(changed))
            throw new InvalidOperationException("Startup cache did not notice a command change.");
        for (int i = 0; i < rowCount; i++)
        {
            if (LegacyStartupImpact(haystacks[i], rows[i].Enabled) !=
                EstimateImpact(haystacks[i], rows[i].Enabled))
                throw new InvalidOperationException("Startup impact classification changed.");
        }
        return (rows, haystacks, rowCount, fingerprintIterations, impactIterations);
    }

    private static string LegacyStartupFingerprint(IReadOnlyList<StartupEntry> items)
    {
            var stamps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in items.Select(x => x.FilePath)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                long stamp = 0;
                try { if (File.Exists(path)) stamp = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
                stamps[path] = stamp;
            }
            return string.Join("|", items.Select(x =>
            {
                long stamp = x.FilePath != null && stamps.TryGetValue(x.FilePath, out var value) ? value : 0;
                return x.Id + ":" + x.Enabled + ":" + x.Command + ":" + stamp;
            }));
        }

    private static string LegacyStartupImpact(string hay, bool enabled)
    {
            if (!enabled) return "Low";
            string[] high = { "steam", "teams", "epic", "battle.net", "adobe", "onedrive", "launcher", "updater", "update.exe" };
            string[] medium = { "spotify", "dropbox", "icloud", "java", "razer", "logitech", "corsair", "asus", "armoury" };
            if (high.Any(hay.Contains)) return "High";
            if (medium.Any(hay.Contains)) return "Medium";
            return "Low";
    }

    private static string RunStartupBenchRunPhase(StartupEntry[] rows, string[] haystacks, int rowCount, int fingerprintIterations, int impactIterations)
    {
        _ = LegacyStartupFingerprint(rows);
        _ = ComputeStartupInsightFingerprint(rows);
        long oldBytes = GC.GetAllocatedBytesForCurrentThread();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        int oldTotal = 0;
        for (int i = 0; i < fingerprintIterations; i++)
            oldTotal += LegacyStartupFingerprint(rows).Length;
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        oldBytes = GC.GetAllocatedBytesForCurrentThread() - oldBytes;

        long newBytes = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        int newTotal = 0;
        for (int i = 0; i < fingerprintIterations; i++)
            newTotal += ComputeStartupInsightFingerprint(rows).Length;
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        newBytes = GC.GetAllocatedBytesForCurrentThread() - newBytes;

        long oldImpactBytes = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        int oldHigh = 0;
        for (int j = 0; j < impactIterations; j++)
            for (int i = 0; i < rowCount; i++)
                if (LegacyStartupImpact(haystacks[i], rows[i].Enabled) == "High") oldHigh++;
        double oldImpactMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        oldImpactBytes = GC.GetAllocatedBytesForCurrentThread() - oldImpactBytes;

        long newImpactBytes = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        int newHigh = 0;
        for (int j = 0; j < impactIterations; j++)
            for (int i = 0; i < rowCount; i++)
                if (EstimateImpact(haystacks[i], rows[i].Enabled) == "High") newHigh++;
        double newImpactMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        newImpactBytes = GC.GetAllocatedBytesForCurrentThread() - newImpactBytes;

        if (oldTotal != newTotal || oldHigh != newHigh ||
            newBytes >= oldBytes || newImpactBytes >= oldImpactBytes)
            throw new InvalidOperationException($"Startup preparation output or allocation regression. oldTotal={oldTotal} newTotal={newTotal} oldHigh={oldHigh} newHigh={newHigh} oldFpAllocB={oldBytes} newFpAllocB={newBytes} oldImpactAllocB={oldImpactBytes} newImpactAllocB={newImpactBytes}");

        return $"STARTUP_INSIGHT_PREPARATION_BENCH_OK entries={rowCount} fpIterations={fingerprintIterations} " +
            $"oldFpMs={oldMs:F3} newFpMs={newMs:F3} oldFpAllocB={oldBytes} newFpAllocB={newBytes} " +
            $"impactIterations={impactIterations} oldImpactMs={oldImpactMs:F3} newImpactMs={newImpactMs:F3} " +
            $"oldImpactAllocB={oldImpactBytes} newImpactAllocB={newImpactBytes} " +
            "samePersistedFingerprint=true enabledChange=true commandChange=true sameImpact=true diskWrites=0";
    }
}

