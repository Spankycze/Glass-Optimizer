using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Management;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{

    private static async Task<(bool Handled, string Result, string Partial, long Existing, System.Net.Http.HttpResponseMessage Response)> DownloadResumeProbePhaseAsync(string url, string basePath, IProgress<DriverDownloadProgress>? progress, CancellationToken token)
    {
        string directory = Path.GetDirectoryName(basePath)!;
        string stem = Path.GetFileNameWithoutExtension(basePath);
        string? resumePartial = Directory.EnumerateFiles(directory, stem + ".*.partial")
            .OrderByDescending(x => new FileInfo(x).LastWriteTimeUtc)
            .FirstOrDefault();
        string partial = resumePartial ?? basePath + ".partial";
        long existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        // HTTP 416 on a resumed download can mean the partial already contains the
        // complete object, but only promote it when the server gives us a trustworthy
        // object length. A missing Content-Range length is not proof of completeness.
        if (existing > 0 && response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            long? remoteLength = response.Content.Headers.ContentRange?.Length;
            if (!remoteLength.HasValue)
            {
                try
                {
                    using var head = new HttpRequestMessage(HttpMethod.Head, url);
                    using var headResponse = await Http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, token);
                    if (headResponse.IsSuccessStatusCode)
                        remoteLength = headResponse.Content.Headers.ContentLength;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    LogService.Info("drivers", "HTTP 416 metadata HEAD unavailable; partial will not be promoted blindly.");
                }
            }

            if (remoteLength.HasValue && existing == remoteLength.Value)
            {
                string existingExt = Path.GetExtension(Path.GetFileNameWithoutExtension(partial));
                string completed = string.IsNullOrWhiteSpace(existingExt) ? basePath : Path.ChangeExtension(basePath, existingExt);
                if (File.Exists(completed)) File.Delete(completed);
                File.Move(partial, completed);
                LogService.Info("drivers", $"Promoted verified completed partial after HTTP 416: {Path.GetFileName(completed)} bytes={existing}");
                progress?.Report(new DriverDownloadProgress(existing, remoteLength));
                return (true, completed, partial, existing, response);
            }

            if (remoteLength.HasValue && existing > remoteLength.Value)
            {
                LogService.Info("drivers", $"Discarding oversized partial after HTTP 416: local={existing} remote={remoteLength.Value}");
                try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                existing = 0;
            }
        }
        return (false, null!, partial, existing, response);
    }

    private static async Task<string> DownloadAttemptStreamPhaseAsync(System.Net.Http.HttpResponseMessage response, string partial, long existing, string basePath, IProgress<DriverDownloadProgress>? progress, CancellationToken token)
    {
        bool rangeIgnored = existing > 0 && response.StatusCode == System.Net.HttpStatusCode.OK;
        if (rangeIgnored)
        {
            // The server ignored Range and is sending the whole object again. Never append
            // that full response to stale bytes: force a clean/truncating write below.
            LogService.Info("drivers", $"Resume Range ignored by server; restarting download from byte 0 (stale={existing}).");
            existing = 0;
        }
        else if (existing > 0 && response.StatusCode != System.Net.HttpStatusCode.PartialContent)
        {
            existing = 0;
        }
        response.EnsureSuccessStatusCode();
        VerifyPartialResponseRange(response.StatusCode, response.Content.Headers.ContentRange, existing);
        string headerName = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName ?? string.Empty;
        headerName = headerName.Trim('"');
        string ext = Path.GetExtension(headerName);
        string final = string.IsNullOrWhiteSpace(ext) ? basePath : Path.ChangeExtension(basePath, ext);
        string resolvedPartial = final + ".partial";
        (partial, existing) = ResolveResumeTarget(partial, resolvedPartial, existing);
        if (existing > 0 && !File.Exists(partial))
            throw new IOException("GPU driver partial disappeared after HTTP Range request.");
        long? content = response.Content.Headers.ContentLength;
        long? total = content.HasValue ? existing + content.Value : null;
        // Close both response/input and the exclusive output handle before promoting
        // the .partial file. Moving while the FileStream is still alive fails on Windows
        // with ERROR_SHARING_VIOLATION and then the next retry can hit HTTP 416.
        {
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = new FileStream(partial, existing > 0 ? FileMode.Open : FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 128, true);
            if (existing > 0)
            {
                // An independent worker may have modified this file after the
                // Range request. Check the exact size under an exclusive file
                // handle; never append at a different offset.
                if (output.Length != existing)
                    throw new InvalidDataException("GPU driver partial length changed during HTTP resume.");
                output.Position = existing;
            }
            byte[] buffer = new byte[1024 * 128]; long received = existing;
            while (true)
            {
                int read = await input.ReadAsync(buffer, token); if (read <= 0) break;
                await output.WriteAsync(buffer.AsMemory(0, read), token); received += read;
                progress?.Report(new DriverDownloadProgress(received, total));
            }
            await output.FlushAsync(token);
        }
        if (File.Exists(final)) File.Delete(final);
        File.Move(partial, final);
        return final;
    }
}

