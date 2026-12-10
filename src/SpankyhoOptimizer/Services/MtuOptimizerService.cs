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

public sealed record MtuAdapterInfo(
    string Name,
    string Description,
    int Ipv4Mtu,
    int Ipv6Mtu,
    long Speed,
    string? Gateway,
    uint Ipv4InterfaceIndex = 0,
    uint Ipv6InterfaceIndex = 0);

public sealed record MtuProbeResult(
    MtuAdapterInfo Adapter,
    string Target,
    int CurrentMtu,
    int RecommendedMtu,
    bool Conclusive,
    string Detail);

// The rollback file outlives the build that wrote it, and the two MTU readers in this
// service answer with different numbers for one interface (1492 in the IP interface row,
// 1488 in the adapter snapshot on an encapped link, measured on this host). A record
// written before the interface-row rule cannot be told apart from a genuine snapshot
// baseline by its values alone, and writing that number back would lower the live MTU
// permanently. `ValueSource` names the API the numbers came from; the empty value is the
// legacy shape. The member is additive, so an older build still deserializes a file
// written here (System.Text.Json skips the unknown name) and this build still reads a
// file written there - the format stays reversible in both directions.
internal sealed record MtuRollbackSnapshot(DateTime CapturedAtUtc, string AdapterName, int Ipv4Mtu, int Ipv6Mtu)
{
    internal const string InterfaceRowSource = "ip-interface-row";
    public string ValueSource { get; init; } = string.Empty;
    // Derived from ValueSource, so it is not written to the file: a second field for
    // the same fact could contradict the first one after a format change.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTrustedSource =>
        string.Equals(ValueSource, InterfaceRowSource, StringComparison.Ordinal);
}

public static partial class MtuOptimizerService
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private const ushort AfInet = 2;
    private const ushort AfInet6 = 23;

    private static readonly string RollbackPath = Path.Combine(LogService.Root, "mtu-rollback.json");
    private static readonly object RecommendationCacheLock = new();
    private static string _recommendationCacheKey = string.Empty;
    private static MtuProbeResult? _recommendationCache;
    private static DateTime _recommendationCacheAtUtc;
    private static readonly TimeSpan RecommendationCacheTtl = TimeSpan.FromMinutes(10);
    public static bool HasRollbackSnapshot => File.Exists(RollbackPath);

    // Whether the stored record is one `RestoreOriginalAsync` would actually write back.
    // The network section states "původní stav: uložen", so it has to distinguish a
    // baseline this build trusts from a legacy record without the source marker, which is
    // refused below; only the marker is inspected and the file is never rewritten here.
    public static async Task<bool> RollbackSnapshotIsTrustedAsync(CancellationToken token)
    {
        try
        {
            if (!File.Exists(RollbackPath)) return false;
            string json = await File.ReadAllTextAsync(RollbackPath, token).ConfigureAwait(false);
            var snapshot = JsonSerializer.Deserialize<MtuRollbackSnapshot>(json);
            return snapshot is not null && snapshot.HasTrustedSource;
        }
        catch (OperationCanceledException) { throw; }
        // An unreadable or malformed record is not a restore the UI may promise.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    // The one eligibility rule, asked by the interactive path here and by the
    // privileged worker (`WorkerMutationService.SetInterfaceMtuAsync`). Before this
    // merge the section offered an adapter that the worker refused: the UI predicate
    // ignored the link speed while the worker required `Speed > 0`, so an adapter that
    // reported no capacity produced a rejected write instead of no candidate.
    // `Status == 1` in the worker snapshot and `IsUp` in the MTU snapshot are the same
    // `OperStatus` field, and `Speed` is `TransmitLinkSpeed` in both native writers, so
    // the comparison is exact; only the description column is missing from the worker
    // snapshot, which is why it passes null and the rule stays a superset of its guard.
    internal static bool IsEligibleMtuAdapter(
        string name, string? description, uint type, bool isUp, ulong speed)
    {
        if (!isUp || speed == 0 || type is 24 or 131) return false;
        string text = (name + " " + description).ToLowerInvariant();
        string[] blocked = { "vpn", "tap", "tun", "hyper-v", "virtual", "loopback", "wireguard", "wintun", "wfp", "lightweight filter", "filter-", "vethernet", "bluetooth" };
        return !blocked.Any(text.Contains);
    }

    private static bool IsUsable((string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast) nic) =>
        IsEligibleMtuAdapter(nic.Name, nic.Description, nic.Type, nic.IsUp, nic.Speed);

    // Windows stores the MTU this service writes in the IP interface row (NlMtu,
    // read by spanky_try_get_interface_mtus and written by spanky_try_set_interface_mtu).
    // The adapter snapshot column is the link MTU from GetAdaptersAddresses, a
    // different API that can report a different number for the same interface
    // (1492 in the interface row versus 1488 in the snapshot on an encapped
    // link). Every decision therefore reads the interface row; comparing or
    // storing the snapshot value would report an accepted change as a failure and
    // the compensating write would lower the live MTU permanently.
    private static bool TryReadNlMtu(uint interfaceIndex, ushort family, out int mtu)
    {
        mtu = 0;
        if (interfaceIndex == 0) return false;
        if (!RustNativeCore.TryGetInterfaceMtu(interfaceIndex, family, out uint native)) return false;
        if (native > int.MaxValue) return false;
        mtu = (int)native;
        return mtu > 0;
    }

    private static MtuAdapterInfo? ToInfo((string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast) nic)
    {
        try
        {
            uint ipv4Index = nic.Ipv4Index, ipv6Index = nic.Ipv6Index;
            // Snapshot column is the display fallback only; Apply/Restore/ReadBack
            // consult TryReadNlMtu so a foreign API value never drives a write.
            int ipv4 = nic.Mtu <= int.MaxValue ? (int)nic.Mtu : 0;
            int ipv6 = 0;
            if (RustNativeCore.TryGetInterfaceMtu(ipv4Index, AfInet, out uint nativeV4) && nativeV4 is >= 576 and <= 9000)
                ipv4 = (int)nativeV4;
            if (RustNativeCore.TryGetInterfaceMtu(ipv6Index, AfInet6, out uint nativeV6) && nativeV6 is >= 1280 and <= 9000)
                ipv6 = (int)nativeV6;
            return new(nic.Name, nic.Description, ipv4, ipv6, nic.Speed <= long.MaxValue ? (long)nic.Speed : long.MaxValue,
                nic.Gateway, ipv4Index, ipv6Index);
        }
        catch { return null; }
    }
    public static Task<MtuAdapterInfo> GetActiveAdapterAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        FaultInjectionService.ThrowIfInjected("network.adapter-enumeration");

        var candidates = ReadCandidates();
        if (candidates == null) throw new InvalidOperationException("Nativní snapshot síťových adaptérů není dostupný.");
        var activeCandidates = candidates.ToArray();
        var info = activeCandidates
            .Where(x => !string.IsNullOrWhiteSpace(x.Gateway))
            .OrderByDescending(x => x.Speed)
            .FirstOrDefault();

        info ??= activeCandidates.OrderByDescending(x => x.Speed).FirstOrDefault();

        if (info == null)
            throw new InvalidOperationException("Nebyl nalezen aktivní fyzický síťový adaptér.");

        return Task.FromResult(info);
    }

    private static List<MtuAdapterInfo>? ReadCandidates() =>
        RustNativeCore.TryGetMtuAdapterSnapshot()?.Where(IsUsable).Select(ToInfo)
            .Where(x => x != null).Cast<MtuAdapterInfo>().ToList();

    private static MtuAdapterInfo? GetAdapterByName(string adapterName) =>
        RustNativeCore.TryGetMtuAdapterSnapshot()?.Where(IsUsable).Select(ToInfo)
            .FirstOrDefault(x => x != null && x.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase));

    private static string[] ReadDnsFingerprint(string adapterName) =>
        RustNativeCore.TryGetMtuAdapterSnapshot()?.FirstOrDefault(x =>
            x.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase)).Dns ?? Array.Empty<string>();

    private static async Task<bool> CanReachInternetAsync(CancellationToken token)
    {
        await FaultInjectionService.InjectAsync("network.connectivity", token).ConfigureAwait(false);
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await client.ConnectAsync(IPAddress.Parse("1.1.1.1"), 443, timeout.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch { return false; }
    }

    private static async Task<MtuAdapterInfo> ReadBackAsync(
        MtuAdapterInfo before,
        int expectedIpv4,
        int? expectedIpv6,
        CancellationToken token)
    {
        int[] delays = { 80, 180, 350, 700 };
        MtuAdapterInfo? last = null;
        foreach (int delay in delays)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(delay, token).ConfigureAwait(false);
            MtuAdapterInfo? current = GetAdapterByName(before.Name);
            if (current == null) continue;
            uint ipv4Index = current.Ipv4InterfaceIndex != 0 ? current.Ipv4InterfaceIndex : before.Ipv4InterfaceIndex;
            uint ipv6Index = current.Ipv6InterfaceIndex != 0 ? current.Ipv6InterfaceIndex : before.Ipv6InterfaceIndex;
            // An unreadable interface row stays 0, which makes the caller report an
            // unconfirmed change instead of accepting the snapshot column.
            TryReadNlMtu(ipv4Index, AfInet, out int nowIpv4);
            TryReadNlMtu(ipv6Index, AfInet6, out int nowIpv6);
            last = current with
            {
                Ipv4Mtu = nowIpv4,
                Ipv6Mtu = expectedIpv6.HasValue ? nowIpv6 : current.Ipv6Mtu
            };
            bool ipv4Ok = nowIpv4 == expectedIpv4;
            bool ipv6Ok = !expectedIpv6.HasValue || nowIpv6 == expectedIpv6.Value;
            if (ipv4Ok && ipv6Ok) return last;
        }

        return last ?? throw new InvalidOperationException(
            $"Síťový adaptér '{before.Name}' po MTU změně zmizel.");
    }

    private static async Task SetInterfaceMtuAsync(uint index, ushort family, int mtu, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (index == 0) throw new InvalidOperationException("Native IP interface index is unavailable.");
        if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
        {
            await WorkerClientService.RunAsync<WorkerAck>("interface-mtu-set",
                WorkerPayloads.Encode(new InterfaceMtuChangeRequest(
                    GetAdapterByNameIndex(index)?.Name ?? throw new InvalidOperationException("Adapter changed before MTU update."),
                    index, family, checked((uint)mtu))),
                TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            return;
        }
        if (!RustNativeCore.TrySetInterfaceMtu(index, family, checked((uint)mtu)))
            throw new InvalidOperationException($"NativeCore MTU update failed (family={family}, index={index}).");
    }

    private static MtuAdapterInfo? GetAdapterByNameIndex(uint index) =>
        RustNativeCore.TryGetMtuAdapterSnapshot()?.Where(IsUsable).Select(ToInfo)
            .FirstOrDefault(info => info != null &&
                (info.Ipv4InterfaceIndex == index || info.Ipv6InterfaceIndex == index));

    private static string BuildRecommendationCacheKey(MtuAdapterInfo adapter) =>
        $"{adapter.Name}|{adapter.Ipv4Mtu}|{adapter.Gateway}|{string.Join(",", ReadDnsFingerprint(adapter.Name))}";

    private static MtuProbeResult CacheRecommendation(string key, MtuProbeResult result)
    {
        lock (RecommendationCacheLock)
        {
            _recommendationCacheKey = key;
            _recommendationCache = result;
            _recommendationCacheAtUtc = DateTime.UtcNow;
        }
        return result;
    }

    public static void InvalidateRecommendationCache()
    {
        lock (RecommendationCacheLock)
        {
            _recommendationCacheKey = string.Empty;
            _recommendationCache = null;
            _recommendationCacheAtUtc = default;
        }
    }


}
