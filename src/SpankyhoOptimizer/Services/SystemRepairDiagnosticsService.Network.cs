using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{
    public static async Task FlushNetworkAsync(CancellationToken token = default)
    {
        if (!WorkerExecutionContext.IsWorker) { await WorkerClientService.RunAsync<WorkerAck>("repair-network", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false); return; }
        await FlushNetworkLocalAsync(token);
    }

    internal static async Task<WorkerAck> FlushNetworkLocalAsync(CancellationToken token = default)
    {
        // DnsFlushResolverCache is the whole of `ipconfig /flushdns`; the tool stays
        // for an older native core or a refused call, with the same failure text.
        if (!RustNativeCore.TryFlushDnsCache(out int flushCode) || flushCode != 0)
        {
            var dns = await ProcessRunner.RunAsync("ipconfig.exe", "/flushdns", TimeSpan.FromSeconds(20), token);
            if (!dns.Success) throw new InvalidOperationException(dns.StdErr + dns.StdOut);
        }
        var winsock = await ProcessRunner.RunAsync("netsh.exe", "winsock reset", TimeSpan.FromSeconds(25), token);
        if (!winsock.Success) throw new InvalidOperationException(winsock.StdErr + winsock.StdOut);
        return new WorkerAck();
    }
}
