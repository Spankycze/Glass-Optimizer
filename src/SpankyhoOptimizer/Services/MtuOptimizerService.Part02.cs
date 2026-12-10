using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class MtuOptimizerService
{
    public static async Task<MtuProbeResult> DetectRecommendedAsync(CancellationToken token = default)
    {
        var adapter = await GetActiveAdapterAsync(token).ConfigureAwait(false);
        string cacheKey = BuildRecommendationCacheKey(adapter);
        lock (RecommendationCacheLock)
        {
            if (_recommendationCache != null &&
                string.Equals(_recommendationCacheKey, cacheKey, StringComparison.Ordinal) &&
                DateTime.UtcNow - _recommendationCacheAtUtc < RecommendationCacheTtl)
            {
                LogService.Info("network", $"MTU_RECOMMENDATION_CACHE_HIT adapter={adapter.Name} mtu={_recommendationCache.RecommendedMtu}");
                return _recommendationCache;
            }
        }

        string[] targets = { "1.1.1.1", "8.8.8.8", "9.9.9.9" };
        var results = new List<MtuProbeResult>(targets.Length);

        foreach (string target in targets)
        {
            token.ThrowIfCancellationRequested();
            var result = await ProbeTargetAsync(adapter, target, token).ConfigureAwait(false);
            if (result.Conclusive) results.Add(result);
        }

        if (results.Count < 2)
            return CacheRecommendation(cacheKey,
                new(adapter, string.Join(", ", targets), adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                    $"Path-MTU byl průkazný jen na {results.Count}/{targets.Length} cílech. Automatická změna se z bezpečnostních důvodů neprovede."));

        int min = results.Min(x => x.RecommendedMtu);
        int max = results.Max(x => x.RecommendedMtu);
        if (max - min > 64)
            return CacheRecommendation(cacheKey,
                new(adapter, string.Join(", ", results.Select(x => x.Target)), adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                    $"Výsledky se příliš liší ({min}–{max}). Síť může používat rozdílné cesty; MTU zůstalo beze změny."));

        int recommended = min;
        string summary = string.Join(" • ", results.Select(x => $"{x.Target}: {x.RecommendedMtu}"));
        return CacheRecommendation(cacheKey,
            new(adapter, string.Join(", ", results.Select(x => x.Target)), adapter.Ipv4Mtu, recommended, true,
                $"Vícecestná detekce {results.Count}/{targets.Length}: {summary}. Použita bezpečná nejnižší potvrzená hodnota {recommended}."));
    }

    private static async Task<MtuProbeResult> ProbeTargetAsync(MtuAdapterInfo adapter, string target, CancellationToken token)
    {
        return await ProbeTargetAsyncPhase(adapter, target, token);
    }

    private static async Task<bool> ProbeNativeDfPayloadAsync(IPAddress target, int payloadBytes, CancellationToken token)
    {
        await FaultInjectionService.InjectAsync("network.mtu-probe", token).ConfigureAwait(false);
        try
        {
            if (target.AddressFamily != AddressFamily.InterNetwork || payloadBytes is < 548 or > 1472)
                return false;
            byte[] addressBytes = target.GetAddressBytes();
            if (addressBytes.Length != 4) return false;
            // IcmpSendEcho expects the DWORD representation of in_addr.s_addr.
            uint destination = BitConverter.ToUInt32(addressBytes);
            Task<bool> probe = Task.Run(() =>
                RustNativeCore.TryIpv4DfEcho(destination, checked((ushort)payloadBytes), 1200, out bool success) && success,
                CancellationToken.None);
            return await probe.WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (Exception) when (!token.IsCancellationRequested) { return false; }
    }

    private static async Task EnsureRollbackSnapshotAsync(
        MtuAdapterInfo adapter,
        int baselineIpv4Mtu,
        int baselineIpv6Mtu,
        CancellationToken token)
    {
        Directory.CreateDirectory(LogService.Root);
        if (File.Exists(RollbackPath))
        {
            try
            {
                string existingJson = await File.ReadAllTextAsync(RollbackPath, token).ConfigureAwait(false);
                var existing = JsonSerializer.Deserialize<MtuRollbackSnapshot>(existingJson);
                // Same adapter AND a baseline whose source this build can name: a legacy
                // record without the marker is replaced by the interface-row value below
                // instead of silently keeping an unverifiable number as the rollback target.
                if (existing != null && existing.HasTrustedSource &&
                    existing.AdapterName.Equals(adapter.Name, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            catch { }
        }

        // The rollback baseline is the interface-row value, never the display
        // fallback, because RestoreOriginalAsync writes this number back.
        var snapshot = new MtuRollbackSnapshot(DateTime.UtcNow, adapter.Name, baselineIpv4Mtu, baselineIpv6Mtu)
        { ValueSource = MtuRollbackSnapshot.InterfaceRowSource };
        await AtomicFileService.WriteTextAsync(
            RollbackPath,
            JsonSerializer.Serialize(snapshot, IndentedJson),
            token).ConfigureAwait(false);
    }


}
