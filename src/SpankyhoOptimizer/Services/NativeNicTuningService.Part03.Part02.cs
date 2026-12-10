using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{
    public static IReadOnlyDictionary<string, string> ReadCapabilities(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var total = System.Diagnostics.Stopwatch.StartNew();
        string name = FindPrimaryAdapterNameFast();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("NativeCore nevrátil aktivní adaptér aktivní trasy.");
        long adapterMs = total.ElapsedMilliseconds;

        int generation;
        lock (CapabilityCacheLock)
        {
            generation = _capabilityCacheGeneration;
            if (_capabilityCache != null &&
                string.Equals(_capabilityCacheAdapter, name, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _capabilityCacheAt <= AdvancedPropertyCacheTtl)
            {
                LogService.Info("performance",
                    $"NIC_CAPABILITY_PHASE adapterMs={adapterMs} cacheHit=true totalMs={total.ElapsedMilliseconds}");
                return _capabilityCache;
            }
        }

        List<NicProperty> properties = new(0);
        RssReadResult rss = new(ProviderReadState.Unsupported, false);
        RscReadResult rsc = new(ProviderReadState.Unsupported, false, false);
        SelectiveSuspendReadResult selective = new(ProviderReadState.Unsupported, "Unsupported");
        long propertiesMs = 0, linkMs = 0;

        return ReadCapabilitiesPhase(token, total, name, adapterMs, generation, properties, rss, rsc, selective, propertiesMs, linkMs);
    }

    private static RssReadResult ReadRssState(string name)
    {
        var row = ReadNicLinkSettings(name);
        if (row is null)
            return new RssReadResult(ProviderReadState.Error, false, NativeUnavailableMessage);
        if (RustNativeCore.TryClassifyNicLinkStates(
                row.Value.Rss, row.Value.RscIpv4, row.Value.RscIpv6, row.Value.SelectiveSuspend, out var cls))
        {
            return cls.RssState switch
            {
                0 => new RssReadResult(ProviderReadState.Supported, cls.RssEnabled != 0),
                1 => new RssReadResult(ProviderReadState.Unsupported, false),
                _ => new RssReadResult(ProviderReadState.Error, false, RejectRead(name, "RSS"))
            };
        }
        int code = row.Value.Rss;
        return code switch
        {
            1 or 0 => new RssReadResult(ProviderReadState.Supported, code == 1),
            LinkMissingProperty => new RssReadResult(ProviderReadState.Supported, false),
            LinkNoRow => new RssReadResult(ProviderReadState.Unsupported, false),
            _ => new RssReadResult(ProviderReadState.Error, false, RejectRead(name, "RSS"))
        };
    }

    private static RscReadResult ReadRscState(string name)
    {
        var row = ReadNicLinkSettings(name);
        if (row is null)
            return new RscReadResult(ProviderReadState.Error, false, false, NativeUnavailableMessage);
        if (RustNativeCore.TryClassifyNicLinkStates(
                row.Value.Rss, row.Value.RscIpv4, row.Value.RscIpv6, row.Value.SelectiveSuspend, out var cls))
        {
            return cls.RscState switch
            {
                0 => new RscReadResult(ProviderReadState.Supported, cls.RscIpv4Enabled != 0, cls.RscIpv6Enabled != 0),
                1 => new RscReadResult(ProviderReadState.Unsupported, false, false),
                _ => new RscReadResult(ProviderReadState.Error, false, false, RejectRead(name, "RSC"))
            };
        }
        int ipv4 = row.Value.RscIpv4;
        int ipv6 = row.Value.RscIpv6;
        if (ipv4 == LinkQueryRejected || ipv6 == LinkQueryRejected)
            return new RscReadResult(ProviderReadState.Error, false, false, RejectRead(name, "RSC"));
        if (ipv4 == LinkNoRow && ipv6 == LinkNoRow)
            return new RscReadResult(ProviderReadState.Unsupported, false, false);
        return new RscReadResult(ProviderReadState.Supported, ipv4 == 1, ipv6 == 1);
    }

    private static SelectiveSuspendReadResult ReadSelectiveSuspend(string name)
    {
        var row = ReadNicLinkSettings(name);
        if (row is null)
            return new SelectiveSuspendReadResult(ProviderReadState.Error, "Error", NativeUnavailableMessage);
        if (RustNativeCore.TryClassifyNicLinkStates(
                row.Value.Rss, row.Value.RscIpv4, row.Value.RscIpv6, row.Value.SelectiveSuspend, out var cls))
        {
            if (cls.SelectiveSuspendState == 2)
                return new SelectiveSuspendReadResult(ProviderReadState.Error, "Error", RejectRead(name, "Selective Suspend"));
            return cls.SelectiveSuspendValue switch
            {
                1 => new SelectiveSuspendReadResult(ProviderReadState.Supported, "Disabled"),
                2 => new SelectiveSuspendReadResult(ProviderReadState.Supported, "Enabled"),
                _ => new SelectiveSuspendReadResult(ProviderReadState.Unsupported, "Unsupported")
            };
        }
        int code = row.Value.SelectiveSuspend;
        if (code == LinkQueryRejected)
            return new SelectiveSuspendReadResult(ProviderReadState.Error, "Error", RejectRead(name, "Selective Suspend"));
        return code switch
        {
            1 => new SelectiveSuspendReadResult(ProviderReadState.Supported, "Disabled"),
            2 => new SelectiveSuspendReadResult(ProviderReadState.Supported, "Enabled"),
            _ => new SelectiveSuspendReadResult(ProviderReadState.Unsupported, "Unsupported")
        };
    }

    private static string RejectRead(string name, string label)
    {
        LogService.Error("nic", label + " read-back rejected for " + name);
        return "provider query rejected";
    }

    private static void SetRssEnabled(string name, bool enabled, CancellationToken token = default)
    {
        RunNicMutationCommand("$ErrorActionPreference='Stop'; " +
            (enabled ? "Enable-NetAdapterRss" : "Disable-NetAdapterRss") +
            " -Name " + PsLiteralPattern(name) + " -NoRestart -ErrorAction Stop", 20000, token);
        InvalidateAdvancedPropertyCache();
    }

    private static void SetSelectiveSuspend(string name, bool enabled, CancellationToken token)
    {
        RunNicMutationCommand("$ErrorActionPreference='Stop'; Set-NetAdapterPowerManagement -Name " + PsLiteralPattern(name) +
            " -SelectiveSuspend " + (enabled ? "Enabled" : "Disabled") + " -NoRestart -ErrorAction Stop", 20000, token);
        InvalidateAdvancedPropertyCache();
    }

    private static string FormatRssState(RssReadResult result) =>
        result.State switch
        {
            ProviderReadState.Supported => result.Enabled ? "Enabled" : "Disabled",
            ProviderReadState.Unsupported => "Unsupported",
            _ => "Detection error: " + (string.IsNullOrWhiteSpace(result.ErrorMessage) ? "provider query failed" : result.ErrorMessage)
        };

    private static string FormatRscState(RscReadResult result) =>
        result.State switch
        {
            ProviderReadState.Supported => result.Ipv4Enabled || result.Ipv6Enabled
                ? $"Enabled (IPv4={(result.Ipv4Enabled ? "On" : "Off")}, IPv6={(result.Ipv6Enabled ? "On" : "Off")})"
                : "Disabled",
            ProviderReadState.Unsupported => "Unsupported",
            _ => "Detection error: " + (string.IsNullOrWhiteSpace(result.ErrorMessage) ? "provider query failed" : result.ErrorMessage)
        };

    private static string FormatSelectiveSuspendState(SelectiveSuspendReadResult result) =>
        result.State switch
        {
            ProviderReadState.Supported => result.Value,
            ProviderReadState.Unsupported => "Unsupported",
            _ => "Detection error: " + (string.IsNullOrWhiteSpace(result.ErrorMessage) ? "provider query failed" : result.ErrorMessage)
        };

    internal static void ValidateProviderReadStateClassificationForSmoke()
    {
        string rssUnsupported = FormatRssState(new RssReadResult(ProviderReadState.Unsupported, false));
        string rssError = FormatRssState(new RssReadResult(ProviderReadState.Error, false, "synthetic rss failure"));
        string rscUnsupported = FormatRscState(new RscReadResult(ProviderReadState.Unsupported, false, false));
        string rscError = FormatRscState(new RscReadResult(ProviderReadState.Error, false, false, "synthetic rsc failure"));
        string selectiveUnsupported = FormatSelectiveSuspendState(new SelectiveSuspendReadResult(ProviderReadState.Unsupported, "Unsupported"));
        string selectiveError = FormatSelectiveSuspendState(new SelectiveSuspendReadResult(ProviderReadState.Error, "Error", "synthetic selective failure"));

        if (rssUnsupported != "Unsupported" || rscUnsupported != "Unsupported" || selectiveUnsupported != "Unsupported")
            throw new InvalidOperationException("NIC provider classification smoke: Unsupported formatting changed.");
        if (!rssError.StartsWith("Detection error:", StringComparison.Ordinal) ||
            !rscError.StartsWith("Detection error:", StringComparison.Ordinal) ||
            !selectiveError.StartsWith("Detection error:", StringComparison.Ordinal))
            throw new InvalidOperationException("NIC provider classification smoke: provider errors are being mislabeled as Unsupported.");
    }
}