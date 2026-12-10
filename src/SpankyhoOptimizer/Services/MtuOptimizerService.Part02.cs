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
        const int minPayload = 548;
        const int maxPayload = 1472;
        int low = minPayload;
        int high = maxPayload;
        int best = -1;
        int replies = 0;

        IPAddress? targetAddress = null;
        if (IPAddress.TryParse(target, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            targetAddress = parsed;
        }
        else
        {
            try
            {
                IPAddress[] addresses = await Dns.GetHostAddressesAsync(target, token).ConfigureAwait(false);
                targetAddress = addresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }

        if (targetAddress == null)
            return new(adapter, target, adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                $"Cíl {target} nemá dostupnou IPv4 adresu pro DF MTU test.");

        while (low <= high)
        {
            token.ThrowIfCancellationRequested();
            int mid = low + ((high - low) / 2);
            bool success = await ProbeNativeDfPayloadAsync(targetAddress, mid, token).ConfigureAwait(false);

            if (success)
            {
                replies++;
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        if (best < 0 || replies == 0)
            return new(adapter, target, adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                $"Cíl {target} neumožnil spolehlivý DF MTU test.");

        int mtu = Math.Clamp(best + 28, 576, 1500);
        return new(adapter, target, adapter.Ipv4Mtu, mtu, true,
            $"Největší potvrzený DF payload {best} B → MTU {mtu}.");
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

    public static async Task<MtuAdapterInfo> RestoreOriginalAsync(CancellationToken token = default)
    {
        if (!File.Exists(RollbackPath))
            throw new InvalidOperationException("Není uložený původní MTU stav.");

        string json = await File.ReadAllTextAsync(RollbackPath, token).ConfigureAwait(false);
        var snapshot = JsonSerializer.Deserialize<MtuRollbackSnapshot>(json)
            ?? throw new InvalidOperationException("MTU rollback snapshot je neplatný.");

        // A record from the build that stored the display value cannot be trusted as a
        // write target: 1488 is a legal link MTU and a legal interface-row value, so the
        // honest and the stale baseline are indistinguishable by their numbers alone.
        // Refusing is the only outcome that cannot lower a live MTU; the next apply reads
        // the interface row and rewrites the record with the marker, so restore works again.
        if (!snapshot.HasTrustedSource)
            throw new InvalidOperationException(
                "Záznam původního MTU neobsahuje značku zdroje hodnoty, pochází z dřívější verze. Obnovení se z bezpečnostních důvodů neprovede; nové zjištění nejlepšího MTU přečte základ ze stejného API, jaké zapisuje, a záznam přepíše.");

        var current = GetAdapterByName(snapshot.AdapterName)
            ?? throw new InvalidOperationException($"Adaptér '{snapshot.AdapterName}' už není aktivní.");

        try
        {
            if (snapshot.Ipv4Mtu > 0)
            {
                if (TryReadNlMtu(current.Ipv4InterfaceIndex, AfInet, out int nowIpv4) && nowIpv4 == snapshot.Ipv4Mtu)
                    LogService.Info("network", $"MTU_RESTORE_SKIPPED adapter={current.Name} family=ipv4 value={snapshot.Ipv4Mtu} reason=already-original");
                else
                    await SetInterfaceMtuAsync(current.Ipv4InterfaceIndex, AfInet, snapshot.Ipv4Mtu, token).ConfigureAwait(false);
            }

            bool restoreIpv6 = snapshot.Ipv6Mtu >= 1280;
            if (restoreIpv6)
            {
                if (TryReadNlMtu(current.Ipv6InterfaceIndex, AfInet6, out int nowIpv6) && nowIpv6 == snapshot.Ipv6Mtu)
                    LogService.Info("network", $"MTU_RESTORE_SKIPPED adapter={current.Name} family=ipv6 value={snapshot.Ipv6Mtu} reason=already-original");
                else
                    await SetInterfaceMtuAsync(current.Ipv6InterfaceIndex, AfInet6, snapshot.Ipv6Mtu, token).ConfigureAwait(false);
            }

            var after = await ReadBackAsync(current, snapshot.Ipv4Mtu, restoreIpv6 ? snapshot.Ipv6Mtu : null, token).ConfigureAwait(false);
            if (after.Ipv4Mtu != snapshot.Ipv4Mtu || (restoreIpv6 && after.Ipv6Mtu != snapshot.Ipv6Mtu))
                throw new InvalidOperationException("Read-back nepotvrdil obnovený původní MTU stav.");

            LogService.Info("network", $"MTU_RESTORE_OK adapter={after.Name} ipv4={after.Ipv4Mtu} ipv6={after.Ipv6Mtu}");
            return after;
        }
        finally
        {
            // A failed second-family write or a canceled read-back can follow a
            // restore that already landed; ApplyAsync invalidates in its catch,
            // restore must not keep the old recommendation after live changes.
            InvalidateRecommendationCache();
        }
    }

    public static async Task<MtuAdapterInfo> ApplyAsync(
        int mtu,
        bool applyIpv6 = false,
        CancellationToken token = default)
    {
        if (mtu < 576 || mtu > 9000)
            throw new ArgumentOutOfRangeException(nameof(mtu), "MTU musí být v rozsahu 576–9000.");
        if (applyIpv6 && mtu < 1280)
            throw new ArgumentOutOfRangeException(nameof(mtu), "IPv6 MTU nesmí být nižší než 1280.");

        var before = await GetActiveAdapterAsync(token).ConfigureAwait(false);
        if (!TryReadNlMtu(before.Ipv4InterfaceIndex, AfInet, out int baselineIpv4))
            throw new InvalidOperationException(
                "Současné IPv4 MTU nelze přečíst z IP interface row; zásah se z bezpečnostních důvodů neprovede.");
        bool haveIpv6Baseline = TryReadNlMtu(before.Ipv6InterfaceIndex, AfInet6, out int baselineIpv6);
        if (applyIpv6 && !haveIpv6Baseline)
            throw new InvalidOperationException(
                "Současné IPv6 MTU nelze přečíst z IP interface row; zásah se z bezpečnostních důvodů neprovede.");

        await EnsureRollbackSnapshotAsync(before, baselineIpv4, baselineIpv6, token).ConfigureAwait(false);
        string name = before.Name;
        string[] dnsBefore = ReadDnsFingerprint(name);
        bool hadConnectivity = await CanReachInternetAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        bool ipv4MayHaveChanged = false;
        bool ipv6MayHaveChanged = false;

        async Task RollbackAsync()
        {
            if (!ipv4MayHaveChanged && !ipv6MayHaveChanged) return;
            var errors = new List<Exception>();
            // A write may have succeeded before its acknowledgement failed. Restore
            // every attempted family, even if restoring the other family fails.
            foreach (var (index, family, baseline, attempted) in new[]
            {
                (before.Ipv4InterfaceIndex, AfInet, baselineIpv4, ipv4MayHaveChanged),
                (before.Ipv6InterfaceIndex, AfInet6, baselineIpv6, ipv6MayHaveChanged)
            })
            {
                if (!attempted) continue;
                try
                {
                    await SetInterfaceMtuAsync(index, family, baseline, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            try
            {
                var restored = await ReadBackAsync(before, baselineIpv4,
                    ipv6MayHaveChanged ? baselineIpv6 : null, CancellationToken.None).ConfigureAwait(false);
                if (restored.Ipv4Mtu != baselineIpv4 ||
                    (ipv6MayHaveChanged && restored.Ipv6Mtu != baselineIpv6))
                    throw new InvalidOperationException("Read-back nepotvrdil automatické obnovení původního MTU.");
            }
            catch (Exception ex) { errors.Add(ex); }
            if (errors.Count > 0)
                throw new AggregateException("Automatické obnovení původního MTU se nepodařilo ověřit.", errors);
            LogService.Info("network", $"MTU_AUTO_ROLLBACK_OK adapter={name} ipv4={baselineIpv4} ipv6={baselineIpv6}");
        }

        try
        {
            if (baselineIpv4 == mtu)
                LogService.Info("network", $"MTU_APPLY_SKIPPED adapter={before.Name} family=ipv4 value={mtu} reason=already-target");
            else
            {
                token.ThrowIfCancellationRequested();
                ipv4MayHaveChanged = true;
                await SetInterfaceMtuAsync(before.Ipv4InterfaceIndex, AfInet, mtu, token).ConfigureAwait(false);
            }

            if (applyIpv6)
            {
                if (baselineIpv6 == mtu)
                    LogService.Info("network", $"MTU_APPLY_SKIPPED adapter={before.Name} family=ipv6 value={mtu} reason=already-target");
                else
                {
                    token.ThrowIfCancellationRequested();
                    ipv6MayHaveChanged = true;
                    await SetInterfaceMtuAsync(before.Ipv6InterfaceIndex, AfInet6, mtu, token).ConfigureAwait(false);
                }
            }

            var after = await ReadBackAsync(before, mtu, applyIpv6 ? mtu : null, token).ConfigureAwait(false);
            var activeAfter = await GetActiveAdapterAsync(token).ConfigureAwait(false);
            if (!string.Equals(activeAfter.Name, before.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Aktivní adaptér se během MTU změny změnil.");
            bool ipv4ClampedDown = after.Ipv4Mtu > 0 && after.Ipv4Mtu < mtu;
            if (after.Ipv4Mtu != mtu && !ipv4ClampedDown)
                throw new InvalidOperationException($"Read-back IPv4 MTU nepotvrdil {mtu}; aktuální hodnota je {after.Ipv4Mtu}.");
            if (applyIpv6 && after.Ipv6Mtu != mtu)
                throw new InvalidOperationException($"Read-back IPv6 MTU nepotvrdil {mtu}; aktuální hodnota je {after.Ipv6Mtu}.");

            string[] dnsAfter = ReadDnsFingerprint(name);
            if (!dnsBefore.SequenceEqual(dnsAfter, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("DNS se během MTU operace změnilo. MTU bude vráceno; DNS Optimizer touto operací neupravuje.");

            if (hadConnectivity && !await CanReachInternetAsync(token).ConfigureAwait(false))
                throw new InvalidOperationException("Po změně MTU se ztratila konektivita. Původní MTU bude automaticky obnoveno.");

            if (ipv4ClampedDown)
                LogService.Info("network", $"MTU_APPLY_CLAMPED adapter={after.Name} requested={mtu} accepted={after.Ipv4Mtu}");
            InvalidateRecommendationCache();
            LogService.Info("network", $"MTU_APPLY_OK adapter={after.Name} ipv4={after.Ipv4Mtu} ipv6={after.Ipv6Mtu} dnsInvariant=unchanged connectivity={(hadConnectivity ? "verified" : "baseline-offline")}");
            return after;
        }
        catch (Exception applyError)
        {
            InvalidateRecommendationCache();
            try { await RollbackAsync().ConfigureAwait(false); }
            catch (Exception rollbackError)
            {
                LogService.Error("network", "MTU auto rollback failed", rollbackError);
                throw new AggregateException(
                    "Změna MTU selhala a obnovení původního stavu není potvrzeno. Zkontrolujte aktuální MTU adaptéru.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    public static async Task<string> RunReadbackSmokeAsync(CancellationToken token = default)
    {
        var adapter = await GetActiveAdapterAsync(token).ConfigureAwait(false);
        if (adapter.Ipv4Mtu <= 0) throw new InvalidOperationException("MTU smoke: IPv4 MTU nebylo načteno.");
        return $"MTU_SMOKE_OK adapter={adapter.Name} ipv4={adapter.Ipv4Mtu} ipv6={adapter.Ipv6Mtu}";
    }
}
