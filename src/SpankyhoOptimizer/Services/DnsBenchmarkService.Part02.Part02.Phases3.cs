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

    private static async Task<QueryResult> QueryDotAsyncPhase(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token, System.Diagnostics.Stopwatch sw)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeoutMs);
            string host = server.Address;
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, server.Port, cts.Token).ConfigureAwait(false);
            await using var ssl = new SslStream(tcp.GetStream(), false);
            string tlsHost = string.IsNullOrWhiteSpace(server.TlsHost) ? host : server.TlsHost;
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = tlsHost,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, cts.Token).ConfigureAwait(false);

            byte[] prefix = [(byte)(request.Length >> 8), (byte)(request.Length & 0xff)];
            await ssl.WriteAsync(prefix, cts.Token).ConfigureAwait(false);
            await ssl.WriteAsync(request, cts.Token).ConfigureAwait(false);
            await ssl.FlushAsync(cts.Token).ConfigureAwait(false);

            byte[] len = new byte[2];
            await ReadExactAsync(ssl, len, cts.Token).ConfigureAwait(false);
            int size = (len[0] << 8) | len[1];
            if (size <= 0 || size > 65535) return new(true, false, -1, sw.Elapsed.TotalMilliseconds);
            byte[] data = new byte[size];
            await ReadExactAsync(ssl, data, cts.Token).ConfigureAwait(false);
            sw.Stop();
            return ParseResponse(data, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(false, false, -1, timeoutMs); }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException) { return new(false, false, -1, sw.Elapsed.TotalMilliseconds); }
    }
}
