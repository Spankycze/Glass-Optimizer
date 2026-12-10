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
    // This fingerprint is persisted on disk. Keep the EXACT serialized form of
    // the previous LINQ/string.Join implementation so existing cache files
    // remain valid after an update. A single pass and one builder replace the
    // iterator chain and an intermediate string for every startup entry.
    private static string ComputeStartupInsightFingerprint(IReadOnlyList<StartupEntry> items) =>
        ComputeStartupInsightFingerprint(items, out _);

    private static string ComputeStartupInsightFingerprint(
        IReadOnlyList<StartupEntry> items, out Dictionary<string, long> fileStamps,
        CancellationToken token = default)
    {
        fileStamps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // Typical entries average >128 characters; the old 128*n hint missed
        // a 96-row/12,449-char snapshot by only 161 chars and forced a second
        // large backing char[] allocation in every startup fingerprint pass.
        var builder = new StringBuilder(checked(items.Count * 160));
        for (int i = 0; i < items.Count; i++)
        {
            if ((i & 31) == 0) token.ThrowIfCancellationRequested();
            StartupEntry item = items[i];
            long stamp = 0;
            string? path = item.FilePath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                if (!fileStamps.TryGetValue(path, out stamp))
                {
                    try { if (File.Exists(path)) stamp = File.GetLastWriteTimeUtc(path).Ticks; }
                    catch { stamp = 0; }
                    fileStamps.Add(path, stamp);
                }
            }
            if (i != 0) builder.Append('|');
            builder.Append(item.Id).Append(':').Append(item.Enabled).Append(':')
                .Append(item.Command).Append(':').Append(stamp);
        }
        return builder.ToString();
    }

    private static (string Status, string Signer) GetCachedStartupSignature(
        string path, long stamp,
        Dictionary<string, StartupSignatureEntry> cache,
        Func<string, (string Status, string Signer)> reader,
        DateTime nowUtc)
    {
        if (cache.TryGetValue(path, out var cached) &&
            cached.FileStamp == stamp && nowUtc >= cached.AtUtc &&
            nowUtc - cached.AtUtc < StartupSignatureCacheTtl)
            return (cached.Status, cached.Signer);

        (string status, string signer) = reader(path);
        // Transient I/O/access errors must be retried. Only definitive
        // Signed/Unsigned observations are safe to reuse.
        if (status is not ("Signed" or "Unsigned"))
        {
            cache.Remove(path);
            return (status, signer);
        }
        if (cache.Count >= StartupSignatureCacheLimit && !cache.ContainsKey(path))
            cache.Clear();
        cache[path] = new StartupSignatureEntry(stamp, nowUtc, status, signer);
        return (status, signer);
    }

    internal static string RunStartupSignatureCacheSmoke()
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

    internal static string RunStartupInsightPreparationBenchmark()
    {
        var (rows, haystacks, rowCount, fingerprintIterations, impactIterations) = RunStartupBenchSetupPhase();
        return RunStartupBenchRunPhase(rows, haystacks, rowCount, fingerprintIterations, impactIterations);
    }

    private static StartupInsightCachePayload? TryReadStartupInsightSnapshot() =>
        UserScopedCacheService.TryRead<StartupInsightCachePayload>(
            StartupInsightCacheKey, TimeSpan.FromHours(12), out var value) ? value : null;

    private static void WriteStartupInsightSnapshot(StartupInsightCachePayload payload) =>
        UserScopedCacheService.Write(StartupInsightCacheKey, payload);

    private static (string Status, string Signer) ReadStartupSignatureMetadata(string path)
    {
        if (!File.Exists(path)) return ("NotFound", string.Empty);
        int nativeStage = RustNativeCore.TryReadAuthenticodeSignerMetadata(
            path, out string nativeSigner, out _);
        if (nativeStage == 0) return ("Signed", nativeSigner);
        if (nativeStage == 1) return ("Unsigned", string.Empty);
        try
        {
#pragma warning disable SYSLIB0057
            // CreateFromSignedFile owns a native certificate handle of its own;
            // X509Certificate2 copies it, so both wrappers must be released.
            using var signedFileCertificate = X509Certificate.CreateFromSignedFile(path);
            using var cert = new X509Certificate2(signedFileCertificate);
#pragma warning restore SYSLIB0057
            string signer = cert.GetNameInfo(X509NameType.SimpleName, false);
            if (string.IsNullOrWhiteSpace(signer)) signer = cert.Subject ?? string.Empty;
            return ("Signed", signer);
        }
        catch (CryptographicException) { return ("Unsigned", string.Empty); }
        catch (Exception ex)
        {
            LogService.Error("startup-signature", $"Metadata probe failed for {path}", ex);
            return ("Unknown", string.Empty);
        }
    }

    private static string EstimateImpact(string hay, bool enabled)
    {
        if (!enabled) return "Low";
        foreach (string key in StartupHighImpactTokens)
            if (hay.Contains(key, StringComparison.Ordinal)) return "High";
        foreach (string key in StartupMediumImpactTokens)
            if (hay.Contains(key, StringComparison.Ordinal)) return "Medium";
        return "Low";
    }
}
