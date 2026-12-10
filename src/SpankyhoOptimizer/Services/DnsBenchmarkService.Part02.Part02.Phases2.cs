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

    private static async Task<QueryResult> QueryDoqAsyncPhase(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token, System.Diagnostics.Stopwatch sw)
    {
        try
        {
            if (!QuicConnection.IsSupported) return new(false, false, -1, 0);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeoutMs);

            string sni = string.IsNullOrWhiteSpace(server.TlsHost) ? server.Address : server.TlsHost;
            var options = new QuicClientConnectionOptions
            {
                RemoteEndPoint = new DnsEndPoint(server.Address, server.Port),
                DefaultStreamErrorCode = 0,
                DefaultCloseErrorCode = 0,
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    ApplicationProtocols = [new SslApplicationProtocol("doq")],
                    TargetHost = sni,
                    EnabledSslProtocols = SslProtocols.Tls13
                }
            };

            await using var connection = await QuicConnection.ConnectAsync(options, cts.Token).ConfigureAwait(false);
            await using var stream = await connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, cts.Token).ConfigureAwait(false);
            request[0] = 0;
            request[1] = 0;
            byte[] prefix = [(byte)(request.Length >> 8), (byte)(request.Length & 0xff)];
            await stream.WriteAsync(prefix, cts.Token).ConfigureAwait(false);
            await stream.WriteAsync(request, completeWrites: true, cts.Token).ConfigureAwait(false);

            byte[] len = new byte[2];
            await ReadExactAsync(stream, len, cts.Token).ConfigureAwait(false);
            int size = (len[0] << 8) | len[1];
            if (size <= 0 || size > 65535) return new(true, false, -1, sw.Elapsed.TotalMilliseconds);
            byte[] data = new byte[size];
            await ReadExactAsync(stream, data, cts.Token).ConfigureAwait(false);
            sw.Stop();
            return ParseResponse(data, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(false, false, -1, timeoutMs); }
        catch (Exception ex) when (ex is QuicException or SocketException or IOException or AuthenticationException)
        {
            return new(false, false, -1, sw.Elapsed.TotalMilliseconds);
        }
    }
}
