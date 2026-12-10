using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerMutationService
{

    public static Task<WorkerAck> SetInterfaceMtuAsyncPhase(InterfaceMtuChangeRequest request, System.Collections.Generic.IReadOnlyList<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>? adapters)
    {
        var target = adapters?.FirstOrDefault(x => MtuOptimizerService.IsEligibleMtuAdapter(
                x.Name, null, x.Type, x.Status == 1, x.Speed) &&
            string.Equals(x.Name, request.AdapterName, StringComparison.OrdinalIgnoreCase) &&
            (request.Family == 2 ? x.Ipv4Index : x.Ipv6Index) == request.InterfaceIndex);
        if (target == null) throw new InvalidOperationException("MTU target is no longer an eligible active adapter.");
        // The worker snapshot has no description column, so the text part of the blocklist
        // only ever saw the name here. The published MTU snapshot does carry it, so the
        // adapter is checked against that row too: it has to be eligible in BOTH snapshots.
        // A missing row or an unavailable snapshot adds no refusal - only a description the
        // shared predicate rejects does, which is the case the UI already rejects.
        var described = RustNativeCore.TryGetMtuAdapterSnapshot()?.FirstOrDefault(x =>
            string.Equals(x.Name, request.AdapterName, StringComparison.OrdinalIgnoreCase) &&
            (request.Family == 2 ? x.Ipv4Index : x.Ipv6Index) == request.InterfaceIndex);
        if (described is not null && !MtuOptimizerService.IsEligibleMtuAdapter(
                described.Value.Name, described.Value.Description,
                described.Value.Type, described.Value.IsUp, described.Value.Speed))
            throw new InvalidOperationException("MTU target is no longer an eligible active adapter.");
        if (!RustNativeCore.TrySetInterfaceMtu(request.InterfaceIndex, request.Family, request.Mtu))
            throw new InvalidOperationException("NativeCore IP interface MTU update failed.");
        return Task.FromResult(new WorkerAck());
    }
}
