using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    public static Task<string> DownloadAsync(AppUpdateManifest manifest, CancellationToken token = default) =>
        DownloadAsync(manifest, null, token);

    public static async Task<string> DownloadAsync(
        AppUpdateManifest manifest,
        IProgress<AppUpdateDownloadProgress>? progress,
        CancellationToken token = default)
    {
        if (!IsLocalBridgeManifest(manifest) && !IsGithubManifest(manifest))
            VerifyManifestSignature(manifest);
        if (string.IsNullOrWhiteSpace(manifest.Sha256)) throw new InvalidDataException("Update manifest neobsahuje povinný SHA-256 hash.");
        // Validate the filename before touching the update cache at all.
        // DownloadAsync can be called independently of CheckAsync.
        string path = InstallerDownloadPath(manifest.Version);
        Directory.CreateDirectory(UpdatesRoot);
        PruneDownloads();
        string part = path + ".part";
        try
        {
            if (File.Exists(part)) File.Delete(part);
            string sha;
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var opened = await OpenDownloadStreamAsync(manifest.Url, token).ConfigureAwait(false);
                await using (Stream input = opened.Stream)
                await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    long? total = opened.Total;
                    long received = 0;
                    progress?.Report(new AppUpdateDownloadProgress(0, total));
                    byte[] buffer = new byte[131072];
                    while (true)
                    {
                        int read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
                        if (read == 0) break;
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                        received += read;
                        progress?.Report(new AppUpdateDownloadProgress(received, total));
                    }
                    await output.FlushAsync(token).ConfigureAwait(false);
                    sha = Convert.ToHexString(hash.GetHashAndReset());
                }
            }

            if (!sha.Equals(manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 staženého installeru nesouhlasí s manifestem.");

            // Both input and output handles are closed before promoting .part on Windows.
            File.Move(part, path, true);
            PruneDownloads(path);
            return path;
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }
    }

    // Recheck the manifest version at the actual filesystem write boundary.
    // A caller may invoke DownloadAsync without going through CheckAsync.
    private static string InstallerDownloadPath(string version)
    {
        // Version.TryParse alone is not enough for a filename policy: do not
        // accept whitespace, path separators, or arbitrary manifest text.
        // Numeric dot-separated versions preserve the existing installer name.
        if (string.IsNullOrEmpty(version) || version.Length > 40 ||
            !Version.TryParse(version, out _) ||
            version.Any(ch => ch != '.' && (ch < '0' || ch > '9')))
            throw new InvalidDataException("Update manifest obsahuje neplatnou verzi instalátoru.");
        return Path.Combine(UpdatesRoot, $"Spankyho_Optimizer_{version.Replace('.', '_')}_Setup.exe");
    }

    private static void PruneDownloads(string? preservePath = null)
    {
        try
        {
            if (!Directory.Exists(UpdatesRoot)) return;
            DateTime stalePartCutoff = DateTime.UtcNow - TimeSpan.FromDays(1);
            foreach (string part in Directory.EnumerateFiles(UpdatesRoot, "*.part"))
            {
                try
                {
                    var info = new FileInfo(part);
                    if (info.LastWriteTimeUtc < stalePartCutoff) info.Delete();
                }
                catch { }
            }

            DateTime installerCutoff = DateTime.UtcNow - TimeSpan.FromDays(14);
            var installers = Directory.EnumerateFiles(UpdatesRoot, "*.exe")
                .Select(path => new FileInfo(path))
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .ToArray();

            for (int i = 0; i < installers.Length; i++)
            {
                string full = installers[i].FullName;
                if (!string.IsNullOrWhiteSpace(preservePath) &&
                    string.Equals(full, preservePath, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool overCount = i >= 2;
                bool expired = installers[i].LastWriteTimeUtc < installerCutoff;
                if (!overCount && !expired) continue;
                try { installers[i].Delete(); } catch { }
            }
        }
        catch (Exception ex) { LogService.Error("update", "Update cache cleanup failed", ex); }
    }

    private static async Task<(Stream Stream, long? Total)> OpenDownloadStreamAsync(string url, CancellationToken token)
    {
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            string path = new Uri(url).LocalPath;
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return (file, file.Length);
        }

        HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        return (new ResponseOwnedStream(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false), response), total);
    }

    private sealed class ResponseOwnedStream(Stream inner, HttpResponseMessage owner) : Stream
    {
        private int _disposed;
        public override bool CanRead => inner.CanRead; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => inner.Length; public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush(); public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => inner.ReadAsync(buffer, token);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                inner.Dispose();
                owner.Dispose();
            }
            base.Dispose(disposing);
        }
        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                await inner.DisposeAsync().ConfigureAwait(false);
                owner.Dispose();
            }
            await base.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }
}
