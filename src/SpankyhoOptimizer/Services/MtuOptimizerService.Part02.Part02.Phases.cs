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

    private static async Task<(MtuAdapterInfo Before, int BaselineIpv4, int BaselineIpv6, string Name, string[] DnsBefore, bool HadConnectivity)> ApplyMtuSetupPhaseAsync(int mtu, bool applyIpv6, CancellationToken token)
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
        return (before, baselineIpv4, baselineIpv6, name, dnsBefore, hadConnectivity);
    }

    private static async Task MtuRollbackPhaseAsync(MtuAdapterInfo before, int baselineIpv4, int baselineIpv6, string name, bool ipv4MayHaveChanged, bool ipv6MayHaveChanged)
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

    private static async Task<MtuAdapterInfo> ApplyMtuWriteVerifyPhaseAsync(int mtu, bool applyIpv6, CancellationToken token, MtuAdapterInfo before, int baselineIpv4, int baselineIpv6, string name, string[] dnsBefore, bool hadConnectivity, bool[] flags)
    {
            if (baselineIpv4 == mtu)
                LogService.Info("network", $"MTU_APPLY_SKIPPED adapter={before.Name} family=ipv4 value={mtu} reason=already-target");
            else
            {
                token.ThrowIfCancellationRequested();
                flags[0] = true;
                await SetInterfaceMtuAsync(before.Ipv4InterfaceIndex, AfInet, mtu, token).ConfigureAwait(false);
            }

            if (applyIpv6)
            {
                if (baselineIpv6 == mtu)
                    LogService.Info("network", $"MTU_APPLY_SKIPPED adapter={before.Name} family=ipv6 value={mtu} reason=already-target");
                else
                {
                    token.ThrowIfCancellationRequested();
                    flags[1] = true;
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
}

