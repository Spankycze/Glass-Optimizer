using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class BufferbloatDiagnosticService
{

    private static async Task<Phase> LoadedPhaseAsyncPhase(HttpClient http, bool download,
        CancellationToken token)
    {
        long bytes = 0;
        int active = 0;
        int workers = download ? 4 : 2;
        long maxBytes = download ? MaxDownloadBytes : MaxUploadBytes;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(TimeSpan.FromSeconds(8));
        var jobs = new Task[workers];
        for (int i = 0; i < workers; i++)
        {
            jobs[i] = TrafficAsync();
        }
        try
        {
            // Start real transfers before measuring latency under load.
            await Task.Delay(250, token).ConfigureAwait(false);
            var result = await SampleAsync(download ? "Download zátěž" : "Upload zátěž",
                () => Volatile.Read(ref active) > 0 && Interlocked.Read(ref bytes) > 0, token)
                .ConfigureAwait(false);
            return result with { TransferBytes = Interlocked.Read(ref bytes) };
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(jobs).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }

        async Task TrafficAsync()
        {
            byte[] send = download ? Array.Empty<byte>() : new byte[512 * 1024];
            byte[] receive = download ? new byte[64 * 1024] : Array.Empty<byte>();
            while (!stop.IsCancellationRequested && Interlocked.Read(ref bytes) < maxBytes)
            {
                try
                {
                    Interlocked.Increment(ref active);
                    if (download)
                    {
                        using var request = new HttpRequestMessage(HttpMethod.Get,
                            "https://speed.cloudflare.com/__down?bytes=4194304");
                        using var response = await http.SendAsync(request,
                            HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();
                        await using var stream = await response.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                        int read;
                        while (!stop.IsCancellationRequested &&
                               Interlocked.Read(ref bytes) < maxBytes &&
                               (read = await stream.ReadAsync(receive, stop.Token).ConfigureAwait(false)) > 0)
                            Interlocked.Add(ref bytes, read);
                    }
                    else
                    {
                        using var request = new HttpRequestMessage(HttpMethod.Post,
                            "https://speed.cloudflare.com/__up")
                        { Content = new ByteArrayContent(send) };
                        using var response = await http.SendAsync(request,
                            HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();
                        Interlocked.Add(ref bytes, send.Length);
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (HttpRequestException) { break; }
                catch (IOException) { break; }
                finally { Interlocked.Decrement(ref active); }
            }
        }
    }
}

