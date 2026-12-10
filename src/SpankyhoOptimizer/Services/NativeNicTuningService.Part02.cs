using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{
    private static void SetRscStateCore(string name, bool ipv4, bool ipv6, CancellationToken token = default)
    {
        RunNicMutationCommand("$ErrorActionPreference='Stop'; Set-NetAdapterRsc -Name " + PsLiteralPattern(name) +
            " -IPv4Enabled $" + ipv4.ToString().ToLowerInvariant() +
            " -IPv6Enabled $" + ipv6.ToString().ToLowerInvariant() + " -ErrorAction Stop", 20000, token);
        InvalidateAdvancedPropertyCache();
    }


    public static string ApplyPerformanceProfile(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string adapterName = FindPrimaryAdapterNameFast();
        if (string.IsNullOrWhiteSpace(adapterName))
            throw new InvalidOperationException("Nebyl nalezen adaptér aktivní internetové trasy.");
        InvalidateAdvancedPropertyCache();
        var properties = ReadAdvancedProperties(adapterName);
        var rssBefore = ReadRssState(adapterName);
        var selectiveBefore = ReadSelectiveSuspend(adapterName);
        var log = new List<string> { "Adapter: " + adapterName };
        var planned = new List<(NicProperty Prop, string Value)>();
        var attempted = new List<NicProperty>();
        var targets = new (string Label, string[] Names)[]
        {
            ("Energy-Efficient Ethernet", EeeNames),
            ("Green Ethernet", GreenEthernetNames),
            ("Power Saving Mode", PowerSavingNames),
            ("Gigabit Lite", new[]{"Gigabit Lite","Auto Disable Gigabit","GigaLite"}),
            ("Reduce Speed On Power Down", new[]{"Reduce Speed On Power Down","ReduceSpeedOnPowerDown"})
        };
        foreach (var target in targets)
        {
            var matches = FindProperties(properties, target.Names);
            if (matches.Count == 0) log.Add(target.Label + " = Unsupported by driver");
            foreach (var prop in matches)
            {
                if (prop.DisplayValue.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                {
                    log.Add(prop.DisplayName + " = Disabled (already)");
                    continue;
                }
                // Preflight every value before any write. No mutation without an exact recoverable snapshot.
                if (prop.RegistryValues.Length == 0 || string.IsNullOrWhiteSpace(prop.Path))
                    throw new InvalidOperationException("NIC snapshot missing: " + prop.DisplayName);
                planned.Add((prop, ResolveRegistryValue(prop, "Disabled")));
            }
        }
        bool changeRss = rssBefore.State == ProviderReadState.Supported && !rssBefore.Enabled;
        bool changeSelective = selectiveBefore.State == ProviderReadState.Supported &&
            selectiveBefore.Value.Equals("Enabled", StringComparison.OrdinalIgnoreCase);
        if (!changeRss) log.Add("RSS = " + FormatRssState(rssBefore));
        if (!changeSelective) log.Add("Selective Suspend = " + FormatSelectiveSuspendState(selectiveBefore));
        bool rssAttempted = false, selectiveAttempted = false;
        bool hadConnectivity = planned.Count > 0 || changeRss || changeSelective ? CanReachInternet() : false;
        return RunNicTransaction(() =>
        {
            foreach (var change in planned)
            {
                token.ThrowIfCancellationRequested();
                attempted.Add(change.Prop); // Also restore a provider that writes and then throws.
                ApplyRegistryValue(change.Prop.Path, change.Value, token);
                log.Add(change.Prop.DisplayName + " -> Disabled");
            }
            if (changeRss)
            {
                token.ThrowIfCancellationRequested();
                rssAttempted = true;
                SetRssEnabled(adapterName, true, token);
            }
            if (changeSelective)
            {
                token.ThrowIfCancellationRequested();
                selectiveAttempted = true;
                SetSelectiveSuspend(adapterName, false, token);
            }
            token.ThrowIfCancellationRequested();
            bool changed = attempted.Count > 0 || rssAttempted || selectiveAttempted;
            if (changed)
            {
                RestartAdapterWithCmdlet(adapterName, token);
                WaitForLink(adapterName, token);
                InvalidateAdvancedPropertyCache();
                var actual = ReadAdvancedProperties(adapterName);
                foreach (var change in planned)
                {
                    var value = actual.FirstOrDefault(x => x.RegistryKeyword.Equals(change.Prop.RegistryKeyword,
                        StringComparison.OrdinalIgnoreCase));
                    if (value == null || !value.RegistryValues.SequenceEqual(new[] { change.Value }, StringComparer.Ordinal))
                        throw new InvalidOperationException("NIC read-back mismatch: " + change.Prop.DisplayName);
                }
                if (rssAttempted)
                {
                    var rss = ReadRssState(adapterName);
                    if (rss.State != ProviderReadState.Supported || !rss.Enabled)
                        throw new InvalidOperationException("RSS read-back nepotvrdil Enabled.");
                    log.Add("RSS = Enabled");
                }
                if (selectiveAttempted)
                {
                    var selective = ReadSelectiveSuspend(adapterName);
                    if (selective.State != ProviderReadState.Supported || selective.Value != "Disabled")
                        throw new InvalidOperationException("Selective Suspend read-back nepotvrdil Disabled.");
                    log.Add("Selective Suspend = Disabled");
                }
                if (hadConnectivity && !CanReachInternet())
                    throw new InvalidOperationException("Po NIC Recommended se ztratila konektivita.");
                log.Add("Adapter restart = OK");
            }
            else log.Add("Adapter restart = nebyl potřeba");
            token.ThrowIfCancellationRequested();
            return string.Join(Environment.NewLine, log);
        }, () =>
        {
            var errors = new List<Exception>();
            void Recover(Action action) { try { action(); } catch (Exception ex) { errors.Add(ex); } }
            // Recovery ignores the caller's cancellation and attempts every restoration.
            if (selectiveAttempted) Recover(() => SetSelectiveSuspend(adapterName,
                selectiveBefore.Value == "Enabled", CancellationToken.None));
            if (rssAttempted) Recover(() => SetRssEnabled(adapterName, rssBefore.Enabled));
            for (int i = attempted.Count - 1; i >= 0; i--)
            {
                var snapshot = attempted[i];
                Recover(() => ApplyRegistryValues(snapshot.Path, snapshot.RegistryValues));
            }
            if (attempted.Count > 0 || rssAttempted || selectiveAttempted)
            {
                Recover(() => RestartAdapterWithCmdlet(adapterName));
                Recover(() => VerifyRecoveredConnectivity(adapterName, hadConnectivity));
                foreach (var snapshot in attempted) Recover(() => VerifyRegistrySnapshot(adapterName, snapshot));
                if (rssAttempted) Recover(() =>
                {
                    var rss = ReadRssState(adapterName);
                    if (rss.State != ProviderReadState.Supported || rss.Enabled != rssBefore.Enabled)
                        throw new InvalidOperationException("RSS rollback read-back mismatch.");
                });
                if (selectiveAttempted) Recover(() =>
                {
                    var selective = ReadSelectiveSuspend(adapterName);
                    if (selective.State != ProviderReadState.Supported || selective.Value != selectiveBefore.Value)
                        throw new InvalidOperationException("Selective Suspend rollback read-back mismatch.");
                });
            }
            InvalidateAdvancedPropertyCache();
            if (errors.Count > 0) throw new AggregateException("NIC profile rollback failed.", errors);
        });
    }


    private enum ProviderReadState
    {
        Supported,
        Unsupported,
        Error
    }

    private sealed record RssReadResult(ProviderReadState State, bool Enabled, string? ErrorMessage = null);
    private sealed record RscReadResult(ProviderReadState State, bool Ipv4Enabled, bool Ipv6Enabled, string? ErrorMessage = null);
    private sealed record SelectiveSuspendReadResult(ProviderReadState State, string Value, string? ErrorMessage = null);

    private sealed record NicProperty(string DisplayName, string DisplayValue, string RegistryKeyword, string Path,
        string[] RegistryValues, string[] ValidDisplayValues, string[] ValidRegistryValues);

    private static readonly object AdvancedPropertyCacheLock = new();
    private static readonly TimeSpan AdvancedPropertyCacheTtl = TimeSpan.FromSeconds(8);
    private static string _advancedPropertyCacheAdapter = string.Empty;
    private static DateTime _advancedPropertyCacheAt;
    private static List<NicProperty>? _advancedPropertyCache;
    private static int _advancedPropertyCacheGeneration;

    private static readonly object CapabilityCacheLock = new();
    private static string _capabilityCacheAdapter = string.Empty;
    private static DateTime _capabilityCacheAt;
    private static IReadOnlyDictionary<string, string>? _capabilityCache;
    private static int _capabilityCacheGeneration;

    // Link settings come from one NativeCore row, so the three readers that ask
    // for RSS, RSC and Selective Suspend share it instead of each paying for the
    // whole row. A rejected query is never cached, unlike the other snapshots.
    private static readonly object LinkCacheLock = new();
    private static readonly TimeSpan LinkCacheTtl = TimeSpan.FromSeconds(2);
    private static string _linkCacheAdapter = string.Empty;
    private static DateTime _linkCacheAt;

    internal const int LinkQueryRejected = -3;
    internal const int LinkNoRow = -2;
    internal const int LinkMissingProperty = -1;


}
