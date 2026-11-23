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
    public static void MarkExostenzaCleanupPending(string version)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(ExostenzaCleanupMarkerPath, version + Environment.NewLine + DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex) { LogService.Error("drivers", "Exostenza cleanup marker failed", ex); }
    }

    public static async Task<string?> ReconcilePendingExostenzaAsync(CancellationToken token = default)
    {
        try
        {
            if (!File.Exists(ExostenzaCleanupMarkerPath)) return null;
            string[] lines = await File.ReadAllLinesAsync(ExostenzaCleanupMarkerPath, token).ConfigureAwait(false);
            string version = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(version)) return null;
            if (IsKnownGpuInstallerRunning()) return $"Instaluje se Exostenza {version}";

            DateTime markedUtc = DateTime.MinValue;
            if (lines.Length > 1)
                _ = DateTime.TryParse(lines[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out markedUtc);
            if (markedUtc != DateTime.MinValue &&
                DateTime.UtcNow - markedUtc.ToUniversalTime() < TimeSpan.FromSeconds(20))
                return $"Čekám na potvrzení Exostenza {version}";

            InvalidateDetectionCache();
            var gpu = await DetectPrimaryGpuAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (gpu == null) return $"Exostenza {version}: driver stav nelze ověřit";

            if (string.Equals(gpu.DisplayVersion, version, StringComparison.OrdinalIgnoreCase))
            {
                CleanupExostenzaCache(version, removeCurrentVersion: true);
                try { File.Delete(ExostenzaCleanupMarkerPath); } catch { }
                LogService.Info("drivers", $"EXOSTENZA_INSTALL_VERIFIED version={version}");
                return $"Exostenza {version} nainstalována a ověřena";
            }

            if (markedUtc != DateTime.MinValue &&
                DateTime.UtcNow - markedUtc.ToUniversalTime() > TimeSpan.FromMinutes(10))
            {
                LogService.Info("drivers", $"EXOSTENZA_INSTALL_NOT_CONFIRMED expected={version} actual={gpu.DisplayVersion}");
                try { File.Delete(ExostenzaCleanupMarkerPath); } catch { }
                return $"Exostenza {version} nebyla potvrzena • aktuálně {gpu.DisplayVersion} • lze zkusit instalaci znovu";
            }

            return $"Čekám na potvrzení Exostenza {version} • aktuálně {gpu.DisplayVersion}";
        }
        catch (Exception ex)
        {
            LogService.Error("drivers", "Exostenza pending reconciliation failed", ex);
            return "Exostenza stav nelze ověřit";
        }
    }

    public static async Task<string?> MonitorPendingExostenzaAsync(string expectedVersion, CancellationToken token = default)
    {
        string? last = null;
        for (int i = 0; i < 12; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i > 0) await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            last = await ReconcilePendingExostenzaAsync(token).ConfigureAwait(false);
            string? pending = TryGetPendingExostenzaVersion();
            if (string.IsNullOrWhiteSpace(pending))
            {
                LogService.Info("drivers", $"EXOSTENZA_MONITOR_DONE expected={expectedVersion} state={last ?? "none"}");
                return last;
            }
        }

        LogService.Info("drivers", $"EXOSTENZA_MONITOR_TIMEOUT expected={expectedVersion} state={last ?? "pending"}");
        return last;
    }

    public static void CleanupPendingExostenzaCache()
    {
        try
        {
            if (!File.Exists(ExostenzaCleanupMarkerPath)) return;
            string[] lines = File.ReadAllLines(ExostenzaCleanupMarkerPath);
            string version = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(version)) { File.Delete(ExostenzaCleanupMarkerPath); return; }

            // Never race a still-running NVIDIA/Exostenza installer. A user can reopen
            // Optimizer while setup is still consuming the extracted payload.
            if (IsKnownGpuInstallerRunning())
            {
                LogService.Info("drivers", "Deferred Exostenza cleanup: installer process is still active; keeping marker.");
                return;
            }

            // Give a freshly launched installer a grace window even if its process name is
            // not one of the known NVIDIA setup names. The marker stays persistent for retry.
            if (lines.Length > 1 && DateTime.TryParse(lines[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime markedUtc)
                && DateTime.UtcNow - markedUtc.ToUniversalTime() < TimeSpan.FromMinutes(10))
            {
                LogService.Info("drivers", "Deferred Exostenza cleanup: marker grace period is still active.");
                return;
            }

            // Never delete the current package merely because the grace period expired.
            // Current-version payload is removed only by ReconcilePendingExostenzaAsync after
            // fresh driver read-back confirms the expected version.
            CleanupExostenzaCache(version, removeCurrentVersion: false);
            LogService.Info("drivers", "Pending Exostenza cleanup kept current package until driver read-back confirms success: " + version);
        }
        catch (Exception ex) { LogService.Error("drivers", "Pending Exostenza cleanup failed", ex); }
    }

    public static void CleanupExostenzaCache(string? keepVersion = null, bool removeCurrentVersion = false)
    {
        try
        {
            if (!Directory.Exists(CacheDir)) return;
            foreach (string file in Directory.EnumerateFiles(CacheDir, "Exostenza_Edition_*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                bool isCurrent = !string.IsNullOrWhiteSpace(keepVersion) && name.Contains("_" + keepVersion, StringComparison.OrdinalIgnoreCase);
                if (!isCurrent || removeCurrentVersion)
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            string extractedRoot = Path.Combine(CacheDir, "Extracted");
            if (!Directory.Exists(extractedRoot)) return;
            foreach (string dir in Directory.EnumerateDirectories(extractedRoot, "Exostenza_Edition_*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(dir);
                bool isCurrent = !string.IsNullOrWhiteSpace(keepVersion) && name.Contains("_" + keepVersion, StringComparison.OrdinalIgnoreCase);
                if (!isCurrent || removeCurrentVersion)
                    try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) { LogService.Error("drivers", "Exostenza cache cleanup failed", ex); }
    }

    private static async Task<string> DownloadCoreAsync(DriverReleaseInfo release, IProgress<DriverDownloadProgress>? progress, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl)) throw new InvalidOperationException("Pro tento zdroj není k dispozici přímý download.");
        Directory.CreateDirectory(CacheDir);
        string ext = Path.GetExtension(new Uri(release.DownloadUrl).AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".bin";
        string safeSource = Regex.Replace(release.Source, @"[^A-Za-z0-9_-]+", "_");
        string basePath = Path.Combine(CacheDir, $"{safeSource}_{release.Version}{ext}");
        string? cached = TryGetCachedPackage(release);
        if (cached != null)
        {
            var cachedInfo = new FileInfo(cached);
            progress?.Report(new DriverDownloadProgress(cachedInfo.Length, cachedInfo.Length));
            LogService.Info("drivers", "Using cached package: " + Path.GetFileName(cached));
            return cached;
        }

        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return await DownloadAttemptAsync(release.DownloadUrl, basePath, progress, token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex; LogService.Error("drivers", $"Download attempt {attempt}/3 failed: {release.Source} {release.Version}", ex);
                if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(attempt * 2), token);
            }
        }
        throw new InvalidOperationException("Stažení ovladače selhalo po 3 pokusech.", last);
    }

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
        // The direct URL often has no extension while Google Drive supplies the real
        // .rar name in Content-Disposition. Resume the newest partial for this release
        // instead of looking only for the extensionless basePath.partial.
        string directory = Path.GetDirectoryName(basePath)!;
        string stem = Path.GetFileNameWithoutExtension(basePath);
        string? resumePartial = Directory.EnumerateFiles(directory, stem + ".*.partial")
            .OrderByDescending(x => new FileInfo(x).LastWriteTimeUtc)
            .FirstOrDefault();
        string partial = resumePartial ?? basePath + ".partial";
        long existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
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
                return completed;
            }

            if (remoteLength.HasValue && existing > remoteLength.Value)
            {
                LogService.Info("drivers", $"Discarding oversized partial after HTTP 416: local={existing} remote={remoteLength.Value}");
                try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                existing = 0;
            }
        }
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

    public static void LaunchInstaller(string path, string? arguments = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Instalační soubor nebyl nalezen.", path);
        string fullPath = Path.GetFullPath(path);
        lock (InstallerLaunchLock)
        {
            bool sameRecent = string.Equals(_lastInstallerPath, fullPath, StringComparison.OrdinalIgnoreCase) &&
                              DateTime.UtcNow - _lastInstallerLaunchUtc < TimeSpan.FromMinutes(2);
            bool knownInstallerRunning = IsKnownGpuInstallerRunning();
            if (sameRecent || knownInstallerRunning)
                throw new InvalidOperationException("GPU instalátor už běží nebo byl právě spuštěn. Další instance nebyla otevřena.");

            using var started = Process.Start(new ProcessStartInfo(fullPath, arguments ?? string.Empty)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(fullPath)!
            });
            if (started == null) throw new InvalidOperationException("Instalátor ovladače se nepodařilo spustit.");
            _lastInstallerPath = fullPath;
            _lastInstallerLaunchUtc = DateTime.UtcNow;
            LogService.Info("drivers", "GPU_INSTALLER_LAUNCH_SINGLE_INSTANCE path=" + Path.GetFileName(fullPath));
        }
    }
    public static void OpenSource(string url)
    {
        if (!string.IsNullOrWhiteSpace(url)) ProcessRunner.Open(url);
    }
    public static async Task<DriverReleaseInfo?> ResolveExostenzaDownloadAsync(DriverReleaseInfo release, CancellationToken token = default)
    {
        string html = await Http.GetStringAsync(release.DetailsUrl, token);
        IReadOnlyList<string> ids = RustNativeCore.TryReadGoogleDriveFileIds(html, out IReadOnlyList<string> nativeIds)
            ? nativeIds
            : Regex.Matches(html, @"drive\.google\.com/file/d/([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).Distinct().ToArray();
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
