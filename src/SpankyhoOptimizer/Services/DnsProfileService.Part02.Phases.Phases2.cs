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

    private static void DnsReadbackGuardPhaseBPhase(string[] expected, string[] clean, string[] leaked)
    {
        // Pure read-back tests: a vanished modified adapter must fail, while
        // an adapter that only appeared afterward must not be treated as a leak.
        var ethernet = new DnsAdapterSnapshot("Ethernet", clean);
        var lateAdapter = new DnsAdapterSnapshot("Later VPN", leaked);
        string[] verified = VerifyAppliedAdapterReadback(["Ethernet"], expected,
            [ethernet, lateAdapter]);
        if (verified.Length != 1 || !verified[0].StartsWith("Ethernet:", StringComparison.Ordinal))
            throw new InvalidOperationException("DNS read-back included a non-target adapter.");
        static void DnsGuardRejectReadback(string[] targets, DnsAdapterSnapshot[] observed)
        {
            bool failed = false;
            try { _ = VerifyAppliedAdapterReadback(targets, ["1.1.1.1", "9.9.9.9"], observed); }
            catch (InvalidOperationException) { failed = true; }
            if (!failed)
                throw new InvalidOperationException("DNS read-back wrongly accepted a missing or mismatched target.");
        }
        DnsGuardRejectReadback(["Ethernet"], []);
        DnsGuardRejectReadback(["Ethernet", "Wi-Fi"], [ethernet]);
        DnsGuardRejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", ["1.1.1.1"])]);
        DnsGuardRejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", leaked)]);
        DnsGuardRejectReadback(["Ethernet"], [ethernet, ethernet]);
        DnsGuardRejectReadback([], [ethernet]);

        // Priority order is part of the verified contract: the same set with a
        // swapped primary, and the same swap beside an untouched family, must not
        // be reported as a successful apply.
        DnsGuardRejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet", ["9.9.9.9", "1.1.1.1"])]);
        DnsGuardRejectReadback(["Ethernet"], [new DnsAdapterSnapshot("Ethernet",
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
    }
}

