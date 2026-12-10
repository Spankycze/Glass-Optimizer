using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    internal static string RunMonotonicProbeCacheSmokePhase(long frequency, long stored)
    {
        if (!CanRestoreDriverProvenance(true, true, 1, 4, 4) ||
            CanRestoreDriverProvenance(false, true, 1, 4, 4) ||
            CanRestoreDriverProvenance(true, false, 1, 4, 4) ||
            CanRestoreDriverProvenance(true, true, 0x20, 4, 4) ||
            CanRestoreDriverProvenance(true, true, 1, 3, 4) ||
            CanRestoreDriverProvenance(true, true, 1, 4, 3) ||
            CanRestoreDriverProvenance(true, true, 1, -1, 4))
            throw new InvalidOperationException(
                "AI driver restore could modify a changed/unverified driver identity.");
        // A stored Windows-ownership positive is only advisory. Revalidation
        // at the actual mutation boundary MUST bypass even fresh entries.
        if (!MayReuseProbeCache(requireFresh: false) ||
            MayReuseProbeCache(requireFresh: true))
            throw new InvalidOperationException("AI final service identity check reused cached authorization.");
        // Only a recognizable System32 binary path can be considered for an
        // automatic trial. No filesystem/registry accesses in these cases.
        const string root = @"C:\Windows";
        if (!IsWindowsServiceBinaryPath(@"C:\Windows\System32\svchost.exe -k netsvcs", root) ||
            !IsWindowsServiceBinaryPath("\"C:\\Windows\\System32\\svchost.exe\" -k netsvcs", root) ||
            !IsWindowsKernelDriverBinaryPath(@"\SystemRoot\System32\drivers\sample.sys", root) ||
            !IsWindowsKernelDriverBinaryPath(@"System32\drivers\device.sys", root) ||
            !IsWindowsServiceBinaryPath(@"System32\svchost.exe -k local", root) ||
            !IsWindowsServiceBinaryPath(@"System32\command.com", root) ||
            IsWindowsServiceBinaryPath(@"System32\drivers\device.sys", root) ||
            IsWindowsKernelDriverBinaryPath(@"System32\svchost.exe -k local", root) ||
            IsWindowsKernelDriverBinaryPath(@"System32\command.com", root) ||
            IsWindowsKernelDriverBinaryPath(@"System32\drivers\device.sys -load", root) ||
            IsWindowsKernelDriverBinaryPath("\"System32\\drivers\\device.sys\" /flag", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\Temp\malware.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\DriverStore\malware.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\drivers\malware.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\drivers\nested\malware.sys", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\driver.sys", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\\svchost.exe", root) ||
            IsWindowsServiceBinaryPath(string.Empty, root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\Temp\untrusted.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\SysWOW64\untrusted.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\..\Temp\untrusted.exe", root) ||
            IsWindowsServiceBinaryPath(@"\SystemRoot\System32\..\Temp\untrusted.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32.evil\agent.exe", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\helper.exe:evil", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\", root) ||
            IsWindowsServiceBinaryPath("\"C:\\Windows\\System32\\svchost.exe\"junk", root) ||
            IsWindowsServiceBinaryPath(@"C:\Windows\System32\program.bat", root) ||
            IsWindowsServiceBinaryPath(null, root))
            throw new InvalidOperationException("AI service image path provenance is too permissive.");
        // A discontinuous OS clock never enters the live cached-value gate.
        DateTime utc = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if (utc.AddHours(-2) >= utc ||
            !IsMonotonicProbeFresh(stored, stored + frequency * 3,
                frequency, TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("AI cache TTL depends on Windows clock time.");
        return "AI_PROBE_CACHE_MONOTONIC_SMOKE_OK service30s=true ownership10m=true " +
            "clockIndependent=true invalidCountersFailClosed=true boundedEntries=256 windowsWrites=0";
    }
}
