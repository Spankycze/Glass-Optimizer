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
    internal static string RunReadbackGuardSmoke()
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
        static void ExpectReject(string[] values, AddressFamily family)
        {
            bool rejected = false;
            try { _ = ValidateDnsAddresses(values, family); }
            catch (ArgumentException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException(
                "DNS pre-apply accepted an invalid or cross-family resolver.");
        }
        ExpectReject(["2606:4700:4700::1111"], AddressFamily.InterNetwork);
        ExpectReject(["1.1.1.1"], AddressFamily.InterNetworkV6);
        ExpectReject(["not-an-ip-address"], AddressFamily.InterNetwork);
        ExpectReject(["0.0.0.0"], AddressFamily.InterNetwork);
        ExpectReject(["255.255.255.255"], AddressFamily.InterNetwork);
        ExpectReject(["ff02::1"], AddressFamily.InterNetworkV6);
        ExpectReject(["1"], AddressFamily.InterNetwork);

        // Pure read-back tests: a vanished modified adapter must fail, while
        // an adapter that only appeared afterward must not be treated as a leak.
        var ethernet = new DnsAdapterSnapshot("Ethernet", clean);
        var lateAdapter = new DnsAdapterSnapshot("Later VPN", leaked);
        string[] verified = VerifyAppliedAdapterReadback(["Ethernet"], expected,
            [ethernet, lateAdapter]);
        if (verified.Length != 1 || !verified[0].StartsWith("Ethernet:", StringComparison.Ordinal))
            throw new InvalidOperationException("DNS read-back included a non-target adapter.");
        static void RejectReadback(string[] targets, DnsAdapterSnapshot[] observed)
        {
            bool failed = false;
            try { _ = VerifyAppliedAdapterReadback(targets, ["1.1.1.1", "9.9.9.9"], observed); }
            catch (InvalidOperationException) { failed = true; }
            if (!failed)
                throw new InvalidOperationException("DNS read-back wrongly accepted a missing or mismatched target.");
        }
        RejectReadback(["Ethernet"], []);
        RejectReadback(["Ethernet", "Wi-Fi"], [ethernet]);
        RejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", ["1.1.1.1"])]);
        RejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", leaked)]);
        RejectReadback(["Ethernet"], [ethernet, ethernet]);
        RejectReadback([], [ethernet]);

        // Priority order is part of the verified contract: the same set with a
        // swapped primary, and the same swap beside an untouched family, must not
        // be reported as a successful apply.
        RejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", ["9.9.9.9", "1.1.1.1"])]);
        RejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet",
            ["9.9.9.9", "1.1.1.1", "2606:4700:4700:0:0:0:0:1111"])]);
        // An address family the plan never touches stays outside the comparison,
        // so a correct IPv4 pair beside a foreign IPv6 resolver still verifies.
        string[] foreignFamily = ["1.1.1.1", "9.9.9.9", "2606:4700:4700:0:0:0:0:1111"];
        string[] orderVerified = VerifyAppliedAdapterReadback(["Ethernet"], expected,
            [new DnsAdapterSnapshot("Ethernet", foreignFamily)]);
        if (orderVerified.Length != 1 ||
            FindUnexpectedResolvers(expected, foreignFamily).Length != 0 ||
            ResolversMatchExpectedOrder(expected, ["9.9.9.9", "1.1.1.1"]))
            throw new InvalidOperationException("DNS read-back order verification lost its family scope.");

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
        static void RejectRollback(DnsRollbackSnapshot? backup,
            string[] available)
        {
            bool rejected = false;
            try { _ = ValidateRollbackSnapshot(backup, available); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException(
                    "DNS rollback accepted untrusted, stale or incomplete snapshot data.");
        }
        RejectRollback(null, ["Ethernet"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow, []), ["Ethernet"]);
        RejectRollback(backup, ["Ethernet"]); // one original adapter vanished
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", clean),
             new DnsAdapterSnapshot("ethernet", clean)]), ["Ethernet"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet\\\" -x", clean)]), ["Ethernet\\\" -x"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet\nmalformed", clean)]),
            ["Ethernet\nmalformed"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", ["1.1.1.1 -x"])]), ["Ethernet"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", ["0.0.0.0"])]), ["Ethernet"]);
        RejectRollback(new DnsRollbackSnapshot(DateTime.UtcNow,
            [new DnsAdapterSnapshot("Ethernet", new string[17])]), ["Ethernet"]);
        if (!IsSafeAdapterName("Ethernet") ||
            IsSafeAdapterName("Ethernet" + (char)34 + " -x") ||
            IsSafeAdapterName("Ethernet\nmalformed"))
            throw new InvalidOperationException("DNS adapter name argument fencing regressed.");
        string temp = Path.Combine(Path.GetTempPath(),
            "spanky-dns-rollback-smoke-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(temp, "existing-complete-rollback");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            bool refused = false;
            try
            {
                WriteSnapshotAtomicallyAsync(temp, "interrupted", canceled.Token)
                    .GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { refused = true; }
            if (!refused || File.ReadAllText(temp) != "existing-complete-rollback")
                throw new InvalidOperationException(
                    "Cancelled DNS snapshot write destroyed the last rollback.");
            WriteSnapshotAtomicallyAsync(temp, "complete-new-rollback", CancellationToken.None)
                .GetAwaiter().GetResult();
            if (File.ReadAllText(temp) != "complete-new-rollback" ||
                Directory.GetFiles(Path.GetTempPath(),
                    Path.GetFileName(temp) + ".*.new").Length != 0)
                throw new InvalidOperationException("DNS atomic rollback left incomplete staging data.");
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
        return "DNS_READBACK_GUARD_SMOKE_OK preApplyValidation=7 targetedReadback=8 " +
            "rollbackPreflight=9 atomicFileCancelAndCommit=true networkWrites=0";
    }

    private static bool IsDnsTargetAdapter(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) return false;

        string identity = (nic.Name + " " + nic.Description).ToLowerInvariant();
        if (BlockedAdapterKeywords.Any(identity.Contains)) return false;

        try
        {
            var props = nic.GetIPProperties();
            bool hasIpv4 = props.UnicastAddresses.Any(x =>
                x.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(x.Address));
            bool hasDefaultGateway = props.GatewayAddresses.Any(x =>
                x.Address.AddressFamily == AddressFamily.InterNetwork &&
                !x.Address.Equals(IPAddress.Any) && !x.Address.Equals(IPAddress.None));
            return hasIpv4 && hasDefaultGateway;
        }
        catch { return false; }
    }

    private static IEnumerable<NetworkInterface> ActiveAdapters() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(IsDnsTargetAdapter)
        .OrderByDescending(x => x.Speed);


}
