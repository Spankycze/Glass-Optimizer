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

    private static string SetRscEnabledPhase(bool enabled, CancellationToken token, string adapterName, RscReadResult before, bool hadConnectivity, bool attempted)
    {
        return RunNicTransaction(() =>
        {
            token.ThrowIfCancellationRequested();
            attempted = true;
            SetRscEnabledCore(adapterName, enabled, token);
            WaitForLink(adapterName, token);
            var verify = ReadRscState(adapterName);
            if (verify.State != ProviderReadState.Supported || verify.Ipv4Enabled != enabled || verify.Ipv6Enabled != enabled)
                throw new InvalidOperationException("RSC read-back nepotvrdil požadovaný stav.");
            if (hadConnectivity && !CanReachInternet())
                throw new InvalidOperationException("Po změně RSC se ztratila konektivita.");
            token.ThrowIfCancellationRequested();
            return $"{adapterName} • RSC = {FormatRscState(verify)}";
        }, () =>
        {
            if (!attempted) return;
            var errors = new List<Exception>();
            try { SetRscStateCore(adapterName, before.Ipv4Enabled, before.Ipv6Enabled); }
            catch (Exception ex) { errors.Add(ex); }
            try { VerifyRecoveredConnectivity(adapterName, hadConnectivity); }
            catch (Exception ex) { errors.Add(ex); }
            try
            {
                var restored = ReadRscState(adapterName);
                if (restored.State != ProviderReadState.Supported ||
                    restored.Ipv4Enabled != before.Ipv4Enabled || restored.Ipv6Enabled != before.Ipv6Enabled)
                    throw new InvalidOperationException("RSC rollback read-back mismatch.");
            }
            catch (Exception ex) { errors.Add(ex); }
            if (errors.Count > 0) throw new AggregateException("RSC rollback failed.", errors);
        });
    }
}
