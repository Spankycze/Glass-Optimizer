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
    private static async Task<IReadOnlyList<DnsBenchmarkResult>> RunInternalAsync(
        int? maxServers,
        DnsBenchmarkRunOptions options,
        IProgress<DnsBenchmarkProgress>? progress,
        CancellationToken token,
        IReadOnlyList<DnsResolverDefinition>? selectedServers = null)
    {
        return await RunInternalAsyncPhase(maxServers, options, progress, token, selectedServers);
    }

    private static async Task<QueryResult> QueryAsync(
        DnsResolverDefinition server,
        string domain,
        ushort type,
        int timeoutMs,
        CancellationToken token)
    {
        byte[] request = BuildQuery(domain, type);
        return server.Protocol switch
        {
            DnsResolverProtocol.Doh => await QueryDohAsync(server, request, timeoutMs, token).ConfigureAwait(false),
            DnsResolverProtocol.Dot => await QueryDotAsync(server, request, timeoutMs, token).ConfigureAwait(false),
            DnsResolverProtocol.Doq => await QueryDoqAsync(server, request, timeoutMs, token).ConfigureAwait(false),
            _ => await QueryUdpAsync(server, request, timeoutMs, token).ConfigureAwait(false)
        };
    }

    private static async Task<QueryResult> QueryUdpAsync(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        return await QueryUdpAsyncPhase(server, request, timeoutMs, token, sw);
    }

    private static async Task<QueryResult> QueryDohAsync(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, server.Address);
            msg.Headers.Accept.ParseAdd("application/dns-message");
            msg.Content = new ByteArrayContent(request);
            msg.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/dns-message");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeoutMs);
            using var response = await DohClient.SendAsync(msg, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            byte[] data = await response.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            sw.Stop();
            return response.IsSuccessStatusCode ? ParseResponse(data, sw.Elapsed.TotalMilliseconds) : new(true, false, (int)response.StatusCode, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(false, false, -1, timeoutMs); }
        catch (HttpRequestException) { return new(false, false, -1, sw.Elapsed.TotalMilliseconds); }
    }

    private static async Task<QueryResult> QueryDotAsync(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        return await QueryDotAsyncPhase(server, request, timeoutMs, token, sw);
    }

    private static async Task<QueryResult> QueryDoqAsync(DnsResolverDefinition server, byte[] request, int timeoutMs, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        return await QueryDoqAsyncPhase(server, request, timeoutMs, token, sw);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), token).ConfigureAwait(false);
            if (n == 0) throw new IOException("DNS stream ended early.");
            read += n;
        }
    }

    private static QueryResult ParseResponse(ReadOnlySpan<byte> data, double ms)
    {
        if (data.Length < 12) return new(true, false, -1, ms);
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(2, 2));
        bool response = (flags & 0x8000) != 0;
        int rcode = flags & 0x000f;
        return new(true, response && rcode is 0 or 3, rcode, ms);
    }

    private static byte[] BuildQuery(string domain, ushort type)
    {
        ushort id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        using var ms = new MemoryStream(96);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header[..2], id);
        BinaryPrimitives.WriteUInt16BigEndian(header.Slice(2, 2), 0x0100);
        BinaryPrimitives.WriteUInt16BigEndian(header.Slice(4, 2), 1);
        ms.Write(header);
        foreach (string label in domain.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] bytes = Encoding.ASCII.GetBytes(label);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail[..2], type);
        BinaryPrimitives.WriteUInt16BigEndian(tail.Slice(2, 2), 1);
        ms.Write(tail);
        return ms.ToArray();
    }
}