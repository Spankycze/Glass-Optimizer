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

    private static async Task<MtuProbeResult> ProbeTargetAsyncPhase(MtuAdapterInfo adapter, string target, CancellationToken token)
    {
        const int minPayload = 548;
        const int maxPayload = 1472;
        int low = minPayload;
        int high = maxPayload;
        int best = -1;
        int replies = 0;

        IPAddress? targetAddress = null;
        if (IPAddress.TryParse(target, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            targetAddress = parsed;
        }
        else
        {
            try
            {
                IPAddress[] addresses = await Dns.GetHostAddressesAsync(target, token).ConfigureAwait(false);
                targetAddress = addresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }

        if (targetAddress == null)
            return new(adapter, target, adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                $"Cíl {target} nemá dostupnou IPv4 adresu pro DF MTU test.");

        while (low <= high)
        {
            token.ThrowIfCancellationRequested();
            int mid = low + ((high - low) / 2);
            bool success = await ProbeNativeDfPayloadAsync(targetAddress, mid, token).ConfigureAwait(false);

            if (success)
            {
                replies++;
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        if (best < 0 || replies == 0)
            return new(adapter, target, adapter.Ipv4Mtu, adapter.Ipv4Mtu, false,
                $"Cíl {target} neumožnil spolehlivý DF MTU test.");

        int mtu = Math.Clamp(best + 28, 576, 1500);
        return new(adapter, target, adapter.Ipv4Mtu, mtu, true,
            $"Největší potvrzený DF payload {best} B → MTU {mtu}.");
    }
}

