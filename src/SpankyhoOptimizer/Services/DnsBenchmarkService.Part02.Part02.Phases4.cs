using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsBenchmarkService
{

    private static async Task<QueryResult> QueryUdpAsyncPhase(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token, System.Diagnostics.Stopwatch sw)
    {
        try
        {
            if (!IPAddress.TryParse(server.Address, out var ip)) return new(false, false, -1, 0);
            byte[] responseBuffer = ArrayPool<byte>.Shared.Rent(65507);
            int responseLength = 0;
            double nativeElapsedMs = 0;
            try
            {
                int nativeVerdict = await Task.Run(() => RustNativeCore.TryDnsUdpQuery(
                    ip.ToString(), server.Port, request, timeoutMs, responseBuffer,
                    out responseLength, out nativeElapsedMs), token)
                    .WaitAsync(token).ConfigureAwait(false);
                if (nativeVerdict == 1)
                    return ParseResponse(responseBuffer.AsSpan(0, responseLength), nativeElapsedMs);
                if (nativeVerdict == 2)
                    return new(false, false, -1, nativeElapsedMs);
            }
            finally { ArrayPool<byte>.Shared.Return(responseBuffer); }

            using var udp = new UdpClient(ip.AddressFamily);
            udp.Connect(ip, server.Port);
            await udp.SendAsync(request, request.Length).ConfigureAwait(false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeoutMs);
            var response = await udp.ReceiveAsync(cts.Token).AsTask().ConfigureAwait(false);
            sw.Stop();
            return ParseResponse(response.Buffer, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(false, false, -1, timeoutMs); }
        catch (SocketException) { return new(false, false, -1, sw.Elapsed.TotalMilliseconds); }
    }
}
