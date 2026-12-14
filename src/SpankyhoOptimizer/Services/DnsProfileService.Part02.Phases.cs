using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsProfileService
{

    private static (string[] Expected, string[] Clean, string[] Leaked) DnsReadbackGuardPhaseA()
    {
        string[] expected = ["1.1.1.1", "9.9.9.9"];
        string[] clean = ["1.1.1.1", "9.9.9.9"];
        string[] leaked = ["1.1.1.1", "9.9.9.9", "192.168.1.1"];
        if (FindUnexpectedResolvers(expected, clean).Length != 0)
            throw new InvalidOperationException("DNS read-back guard označil čistý pár jako leak.");
        var unexpected = FindUnexpectedResolvers(expected, leaked);
        if (unexpected.Length != 1 || unexpected[0] != "192.168.1.1")
            throw new InvalidOperationException("DNS read-back guard nezachytil neočekávaný resolver.");

        // Pure pre-apply validation; no DNS or adapter configuration changes.
        string[] v4 = ValidateDnsAddresses(
            [" 1.1.1.1 ", "1.1.1.1", "9.9.9.9"], AddressFamily.InterNetwork);
        string[] v6 = ValidateDnsAddresses(
            ["2606:4700:4700::1111", "2606:4700:4700:0:0:0:0:1111"],
            AddressFamily.InterNetworkV6);
        if (v4.Length != 2 || v4[0] != "1.1.1.1" || v4[1] != "9.9.9.9" ||
            v6.Length != 1 || v6[0] != "2606:4700:4700::1111")
            throw new InvalidOperationException("DNS pre-apply canonicalization/deduplication failed.");
        DnsGuardExpectReject(["2606:4700:4700::1111"], AddressFamily.InterNetwork);
        DnsGuardExpectReject(["1.1.1.1"], AddressFamily.InterNetworkV6);
        DnsGuardExpectReject(["not-an-ip-address"], AddressFamily.InterNetwork);
        DnsGuardExpectReject(["0.0.0.0"], AddressFamily.InterNetwork);
        DnsGuardExpectReject(["255.255.255.255"], AddressFamily.InterNetwork);
        DnsGuardExpectReject(["ff02::1"], AddressFamily.InterNetworkV6);
        DnsGuardExpectReject(["1"], AddressFamily.InterNetwork);
        return (expected, clean, leaked);
    }

    private static void DnsReadbackGuardPhaseB(string[] expected, string[] clean, string[] leaked)
    {
        DnsReadbackGuardPhaseBPhase(expected, clean, leaked);
    }

    private static void DnsReadbackGuardPhaseC(string[] clean)
    {
        // Rollback preflight is entirely in-memory: never call netsh, save a
        // real snapshot, or enumerate/change live network adapters in tests.
        var backup = new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", ["1.1.1.1", "2606:4700:4700:0:0:0:0:1111"]),
             new DnsAdapterSnapshot("Wi-Fi", [])]);
        var checkedBackup = ValidateRollbackSnapshot(backup,
            ["Ethernet", "Wi-Fi", "New unrelated VPN"]);
        if (checkedBackup.Adapters.Length != 2 ||
            checkedBackup.Adapters[0].Servers[1] != "2606:4700:4700::1111" ||
            checkedBackup.Adapters[1].Servers.Length != 0)
            throw new InvalidOperationException("DNS rollback rejected a valid static/DHCP snapshot.");
        DnsGuardRejectRollback(null, ["Ethernet"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow, []), ["Ethernet"]);
        DnsGuardRejectRollback(backup, ["Ethernet"]); // one original adapter vanished
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", clean),
             new DnsAdapterSnapshot("ethernet", clean)]), ["Ethernet"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet\\\" -x", clean)]), ["Ethernet\\\" -x"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet\nmalformed", clean)]),
            ["Ethernet\nmalformed"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", ["1.1.1.1 -x"])]), ["Ethernet"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", ["0.0.0.0"])]), ["Ethernet"]);
        DnsGuardRejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", new string[17])]), ["Ethernet"]);
    }

    private static Task<string> DnsReadbackGuardPhaseDAsync()
    {
        if (!IsSafeAdapterName("Ethernet") ||
            IsSafeAdapterName("Ethernet" + (char)34 + " -x") ||
            IsSafeAdapterName("Ethernet\nmalformed"))
            throw new InvalidOperationException("DNS adapter name argument fencing regressed.");
        string temp = Path.Combine(Path.GetTempPath(),
            "spanky-dns-rollback-smoke-" + Guid.NewGuid().ToString("N") + ".json");
        return DnsReadbackGuardPhaseDPhaseAsync(temp);
    }

    private static void DnsGuardExpectReject(string[] values, AddressFamily family)
    {
        bool rejected = false;
        try { _ = ValidateDnsAddresses(values, family); }
        catch (ArgumentException) { rejected = true; }
        if (!rejected) throw new InvalidOperationException(
            "DNS pre-apply accepted an invalid or cross-family resolver.");
    }

    private static void DnsGuardRejectReadback(string[] targets, DnsAdapterSnapshot[] observed)
    {
        bool failed = false;
        try { _ = VerifyAppliedAdapterReadback(targets, ["1.1.1.1", "9.9.9.9"], observed); }
        catch (InvalidOperationException) { failed = true; }
        if (!failed)
            throw new InvalidOperationException("DNS read-back wrongly accepted a missing or mismatched target.");
    }

    private static void DnsGuardRejectRollback(DnsRollbackSnapshot? backup,
        string[] available)
    {
        bool rejected = false;
        try { _ = ValidateRollbackSnapshot(backup, available); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected)
            throw new InvalidOperationException(
                "DNS rollback accepted untrusted, stale or incomplete snapshot data.");
    }

}
