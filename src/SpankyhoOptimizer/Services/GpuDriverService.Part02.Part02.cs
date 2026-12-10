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
    // Keep the on-disk byte count paired to the offset sent in the Range
    // request. Do not silently resume from a different .partial file.
    private static (string Path, long Offset) ResolveResumeTarget(
        string partial, string resolvedPartial, long requestedOffset)
    {
        // "partial" was measured before we sent Range: requestedOffset.
        // Content-Disposition may specify a different extension, but a
        // similarly named partial at that extension belongs to a different
        // transfer and MUST NOT replace the file we actually requested.
        // Keep the requested file until a complete download can be renamed
        // to the resolved final filename.
        _ = resolvedPartial;
        return (partial, requestedOffset);
    }

    private static void VerifyPartialResponseRange(
        System.Net.HttpStatusCode status,
        System.Net.Http.Headers.ContentRangeHeaderValue? range,
        long requestedOffset)
    {
        if (status != System.Net.HttpStatusCode.PartialContent) return;
        // A 206 response cannot be appended unless it begins at the exact
        // offset sent in the request, even if the server reports success.
        if (range == null || !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
            range.From != requestedOffset ||
            range.To == null || range.To < requestedOffset ||
            (range.Length.HasValue && range.To >= range.Length.Value))
            throw new InvalidDataException(
                $"GPU driver resume rejected inconsistent HTTP Content-Range for offset {requestedOffset}.");
    }

    internal static string RunResumeIntegritySmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-gpu-resume-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string source = Path.Combine(root, "driver.bin.partial");
            string competing = Path.Combine(root, "driver.rar.partial");
            File.WriteAllBytes(source, new byte[256]);
            File.WriteAllBytes(competing, new byte[512]);
            var chosen = ResolveResumeTarget(source, competing, requestedOffset: 256);
            if (!string.Equals(chosen.Path, source, StringComparison.OrdinalIgnoreCase) ||
                chosen.Offset != 256 ||
                new FileInfo(competing).Length != 512 ||
                new FileInfo(source).Length != 256)
                throw new InvalidOperationException(
                    "GPU resume reused a different partial than the HTTP Range request.");

            bool wrongStartRejected = false;
            try
            {
                VerifyPartialResponseRange(System.Net.HttpStatusCode.PartialContent,
                    new System.Net.Http.Headers.ContentRangeHeaderValue(128, 255, 512), 256);
            }
            catch (InvalidDataException) { wrongStartRejected = true; }
            if (!wrongStartRejected)
                throw new InvalidOperationException(
                    "GPU resume accepted a response whose Content-Range starts at the wrong byte.");

            VerifyPartialResponseRange(System.Net.HttpStatusCode.PartialContent,
                new System.Net.Http.Headers.ContentRangeHeaderValue(256, 511, 512), 256);
            VerifyPartialResponseRange(System.Net.HttpStatusCode.OK, null, 256);
            return "GPU_RESUME_INTEGRITY_SMOKE_OK competingPartialPreserved=true rangeMismatchRejected=true remoteCalls=0";
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task<string> DownloadAttemptAsync(string url, string basePath, IProgress<DriverDownloadProgress>? progress, CancellationToken token)
    {
        var (probeHandled, probeResult, partial, existing, response) = await DownloadResumeProbePhaseAsync(url, basePath, progress, token);
        if (probeHandled) return probeResult;
        using var responseOwner = response;
        return await DownloadAttemptStreamPhaseAsync(response, partial, existing, basePath, progress, token);
    }

    public static void OpenSource(string url)
    {
        if (!string.IsNullOrWhiteSpace(url)) ProcessRunner.Open(url);
    }

    [GeneratedRegex(@"drive\.google\.com/file/d/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex GoogleDriveFileIdRegex();

    public static async Task<DriverReleaseInfo?> ResolveExostenzaDownloadAsync(DriverReleaseInfo release, CancellationToken token = default)
    {
        string html = await Http.GetStringAsync(release.DetailsUrl, token);
        IReadOnlyList<string> ids = RustNativeCore.TryReadGoogleDriveFileIds(html, out IReadOnlyList<string> nativeIds)
            ? nativeIds
            : GoogleDriveFileIdRegex().Matches(html).Select(m => m.Groups[1].Value).Distinct().ToArray();
        foreach (string id in ids)
        {
            string direct = "https://drive.usercontent.google.com/download?id=" + id + "&export=download&confirm=t";
            using var req = new HttpRequestMessage(HttpMethod.Head, direct); using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token);
            if (!resp.IsSuccessStatusCode) continue;
            string cd = resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName ?? string.Empty; cd = cd.Trim('\"');
            if (cd.Contains(release.Version, StringComparison.OrdinalIgnoreCase) && cd.Contains("Exostenza", StringComparison.OrdinalIgnoreCase)) return release with { DownloadUrl = direct, Notes = release.Notes + " • " + cd };
        }
        return release;
    }

    public static async Task<string> ExtractArchiveAndFindSetupAsync(string archive, CancellationToken token = default)
    {
        await ArchiveSafetyService.ValidateAsync(archive, token);
        string dir = Path.Combine(CacheDir, "Extracted", Path.GetFileNameWithoutExtension(archive));
        if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
        var r = await ProcessRunner.RunAsync("tar.exe", $"-xf \"{archive}\" -C \"{dir}\"", TimeSpan.FromMinutes(3), token);
        if (!r.Success) throw new InvalidOperationException("Rozbalení driver balíku selhalo: " + (r.StdErr + " " + r.StdOut).Trim());
        ArchiveSafetyService.ValidateExtractedTree(dir);
        string? setup = Directory.EnumerateFiles(dir, "setup.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (setup == null) throw new FileNotFoundException("V rozbaleném driver balíku nebyl nalezen setup.exe.");
        return setup;
    }
}
