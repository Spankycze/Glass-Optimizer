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

    internal static string RunStartupSignatureCacheSmokePhase()
    {
        // Synthetic signature reader: no real certificate I/O, no user changes.
        var cache = new Dictionary<string, StartupSignatureEntry>(StringComparer.OrdinalIgnoreCase);
        DateTime now = new(2026, 10, 13, 0, 0, 0, DateTimeKind.Utc);
        int reads = 0;
        (string Status, string Signer) Read(string path)
        {
            reads++;
            return ("Signed", "Fixture " + reads.ToString());
        }
        var first = GetCachedStartupSignature(@"C:\Apps\Notion.exe", 100, cache, Read, now);
        var hit = GetCachedStartupSignature(@"c:\apps\NOTION.EXE", 100, cache, Read, now.AddMinutes(2));
        if (reads != 1 || first != hit || first.Status != "Signed")
            throw new InvalidOperationException("Unchanged startup signature re-read.");
        var changed = GetCachedStartupSignature(@"C:\Apps\Notion.exe", 101, cache, Read, now.AddMinutes(3));
        if (reads != 2 || changed == first)
            throw new InvalidOperationException("Modified executable reused stale signer.");
        _ = GetCachedStartupSignature(@"C:\Apps\Notion.exe", 101, cache, Read, now.AddMinutes(34));
        if (reads != 3)
            throw new InvalidOperationException("Expired signer cache not refreshed.");
        Func<string, (string Status, string Signer)> sharedReader = Read;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        const int iterations = 32768;
        for (int i = 0; i < iterations; i++)
            _ = GetCachedStartupSignature(@"C:\Apps\Notion.exe", 101, cache, sharedReader, now.AddMinutes(34));
        double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (reads != 3 || allocated != 0)
            throw new InvalidOperationException(
                $"Startup signature hot cache repeated reads={reads} or allocated={allocated} bytes.");
        int transientProbes = 0;
        (string Status, string Signer) Recover(string _)
        {
            transientProbes++;
            return transientProbes == 1 ? ("Unknown", string.Empty) : ("Signed", "Recovered");
        }
        var transientFirst = GetCachedStartupSignature(@"C:\Apps\Locked.exe", 12, cache, Recover, now);
        var transientRetry = GetCachedStartupSignature(@"C:\Apps\Locked.exe", 12, cache, Recover, now);
        if (transientFirst.Status != "Unknown" || transientRetry.Status != "Signed" ||
            transientProbes != 2)
            throw new InvalidOperationException("Transient startup signer error was incorrectly cached.");
        for (int i = 0; i <= StartupSignatureCacheLimit; i++)
            _ = GetCachedStartupSignature($"C:\\Apps\\Fixture-{i}.exe", i + 1, cache, Read, now);
        if (cache.Count > StartupSignatureCacheLimit)
            throw new InvalidOperationException("Startup signature cache grew past the bound.");
        return $"STARTUP_SIGNATURE_CACHE_SMOKE_OK hotReads=0 hotCalls={iterations} " +
            $"hotMs={elapsedMs:F3} allocatedB={allocated} " +
            $"sameFileCaseInsensitive=true changedStampInvalidated=true ttlInvalidated=true " +
            $"boundedCount={cache.Count} max={StartupSignatureCacheLimit} transientRetry=true writes=0";
    }
}

