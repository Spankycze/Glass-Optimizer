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
    private static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    private static string PsLiteralPattern(string value) =>
        "([System.Management.Automation.WildcardPattern]::Escape(" + PsQuote(value) + "))";

    private static string RunNicMutationCommand(string script, int timeoutMs, CancellationToken token = default) => RunNicCommandCore(script, timeoutMs, token, true);

    private static string RunNicCommandCore(string script, int timeoutMs, CancellationToken token, bool waitForMutationSettlement)
    {
        token.ThrowIfCancellationRequested();
        string powershellExe = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var psi = new ProcessStartInfo
        {
            FileName = powershellExe, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("NIC command could not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeoutMs);
        try
        {
            process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult();
            Task.WhenAll(stdout, stderr).WaitAsync(deadline.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            if (waitForMutationSettlement)
            {
                // A dispatched CIM write is not cancelled by terminating its client. Keep the mutation gate
                // until the provider call settles, then let the transaction restore and verify its snapshot.
                LogService.Info("nic", "NIC mutation deadline/cancellation reached; waiting for provider settlement before rollback.");
                process.WaitForExitAsync(CancellationToken.None).GetAwaiter().GetResult();
                Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            }
            else { try { process.Kill(entireProcessTree: true); } catch { } }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("NIC command timeout.");
        }
        string stderrText = stderr.GetAwaiter().GetResult();
        string stdoutText = stdout.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderrText) ? "NIC command failed." : stderrText.Trim());
        return stdoutText;
    }

    private static void ApplyAdvancedPropertyWithCmdlet(string adapterName, string displayName, string displayValue, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(displayName))
            throw new InvalidOperationException("Missing adapter or property name.");
        RunNicMutationCommand("$ErrorActionPreference='Stop'; $p=Get-NetAdapterAdvancedProperty -Name " + PsLiteralPattern(adapterName) +
            " -AllProperties -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " -and $_.DisplayName -eq " + PsQuote(displayName) +
            " }; if (@($p).Count -ne 1) { throw 'NIC property identity is ambiguous or missing' }; " +
            "Set-NetAdapterAdvancedProperty -InputObject $p -DisplayValue " + PsQuote(displayValue) +
            " -NoRestart -ErrorAction Stop", 15000, token);
    }

    private static void RestartAdapterWithCmdlet(string adapterName, CancellationToken token = default)
    {
        FaultInjectionService.ThrowIfInjected("network.adapter-restart");
        RunNicMutationCommand("$ErrorActionPreference='Stop'; $a=Get-NetAdapter -Name " + PsLiteralPattern(adapterName) +
            " -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " }; if (@($a).Count -ne 1) { throw 'NIC adapter identity is ambiguous or missing' }; " +
            "Restart-NetAdapter -InputObject $a -Confirm:$false -ErrorAction Stop", 20000, token);
    }

    private static void ApplyRegistryValue(string path, string value, CancellationToken token = default) => ApplyRegistryValues(path, new[] { value }, token);

    private static void ApplyRegistryValues(string path, IReadOnlyList<string> values, CancellationToken token = default)
    {
        // NetAdapter CDXML requires CIM ModifyInstance operation options, unavailable through legacy WMI Put.
        using var prop = new ManagementObject(GetReadScope(), new ManagementPath(path), null);
        prop.Get();
        string adapterName = prop["Name"]?.ToString() ?? string.Empty;
        string keyword = prop["RegistryKeyword"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(keyword) || values.Count == 0)
            throw new InvalidOperationException("NIC snapshot is missing adapter, keyword or registry values.");
        // Match exact identity: driver keywords often contain literal wildcard characters.
        string script = "$ErrorActionPreference='Stop'; $p=Get-NetAdapterAdvancedProperty -Name " + PsLiteralPattern(adapterName) +
            " -AllProperties -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " -and $_.RegistryKeyword -eq " + PsQuote(keyword) +
            " }; if (@($p).Count -ne 1) { throw 'NIC property identity is ambiguous or missing' }; " +
            "Set-NetAdapterAdvancedProperty -InputObject $p -RegistryValue @(" + string.Join(",", values.Select(PsQuote)) +
            ") -NoRestart -ErrorAction Stop";
        RunNicMutationCommand(script, 15000, token);
    }


    private static void WaitForLink(string name, CancellationToken token)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            token.ThrowIfCancellationRequested();
            int? state = RustNativeCore.TryGetNicMediaConnectState(name);
            if (state is null)
                throw new InvalidOperationException("NativeCore nevrátil stav odkazu adaptéru.");
            if (state == LinkQueryRejected)
                throw new InvalidOperationException("WMI provider odmítl dotaz na stav odkazu adaptéru.");
            // No row yet, or a property the provider did not fill in, is the
            // same "not Up" answer the previous enumeration produced.
            if (state == 1) return;
            Thread.Sleep(400);
        }
        throw new InvalidOperationException("Adaptér se po restartu nevrátil do stavu Up.");
    }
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

        Parallel.Invoke(
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token },
            () => { var sw = System.Diagnostics.Stopwatch.StartNew(); properties = ReadAdvancedProperties(name); propertiesMs = sw.ElapsedMilliseconds; },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                rss = ReadRssState(name);
                rsc = ReadRscState(name);
                selective = ReadSelectiveSuspend(name);
                linkMs = sw.ElapsedMilliseconds;
            });

        token.ThrowIfCancellationRequested();
        LogService.Info("performance",
            $"NIC_CAPABILITY_PHASE adapterMs={adapterMs} propertiesMs={propertiesMs} linkMs={linkMs} totalMs={total.ElapsedMilliseconds}");

        var rxBuffers = FindProperty(properties, ReceiveBufferNames);
        var txBuffers = FindProperty(properties, TransmitBufferNames);
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Adapter"] = name,
            ["Interrupt Moderation"] = FindProperty(properties, InterruptModerationNames)?.DisplayValue ?? "Unsupported",
            ["Flow Control"] = FindProperty(properties, FlowControlNames)?.DisplayValue ?? "Unsupported",
            ["Packet Coalescing"] = FindProperty(properties, PacketCoalescingNames)?.DisplayValue ?? "Unsupported",
            ["Energy Efficient Ethernet"] = FindProperty(properties, EeeNames)?.DisplayValue ?? "Unsupported",
            ["Green Ethernet"] = FindProperty(properties, GreenEthernetNames)?.DisplayValue ?? "Unsupported",
            ["Power Saving Mode"] = FindProperty(properties, PowerSavingNames)?.DisplayValue ?? "Unsupported",
            ["LSO IPv4"] = FindProperty(properties, LsoIpv4Names)?.DisplayValue ?? "Unsupported",
            ["LSO IPv6"] = FindProperty(properties, LsoIpv6Names)?.DisplayValue ?? "Unsupported",
            ["Receive Buffers"] = rxBuffers?.DisplayValue ?? "Unsupported",
            ["Receive Buffers Options"] = rxBuffers == null ? string.Empty : string.Join("\u001F", rxBuffers.ValidDisplayValues),
            ["Transmit Buffers"] = txBuffers?.DisplayValue ?? "Unsupported",
            ["Transmit Buffers Options"] = txBuffers == null ? string.Empty : string.Join("\u001F", txBuffers.ValidDisplayValues),
            ["RSS"] = FormatRssState(rss),
            ["RSC"] = FormatRscState(rsc),
            ["Selective Suspend"] = FormatSelectiveSuspendState(selective)
        };

        lock (CapabilityCacheLock)
        {
            if (generation != _capabilityCacheGeneration)
                throw new InvalidOperationException("Stav síťové karty se během načítání změnil; opakujte načtení.");
            _capabilityCache = snapshot;
            _capabilityCacheAdapter = name;
            _capabilityCacheAt = DateTime.UtcNow;
        }
        return snapshot;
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

    private const string NativeUnavailableMessage = "native read unavailable";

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

    private static string FormatLink(long bitsPerSecond) => bitsPerSecond >= 1_000_000_000
        ? $"{bitsPerSecond / 1_000_000_000d:0.##} Gbps"
        : bitsPerSecond > 0 ? $"{bitsPerSecond / 1_000_000d:0.##} Mbps" : "Unknown";
}
