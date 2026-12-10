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

    public static async Task<string> DownloadAsyncPhase(AppUpdateManifest manifest, IProgress<AppUpdateDownloadProgress>? progress, CancellationToken token, string path, string part)
    {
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
}
