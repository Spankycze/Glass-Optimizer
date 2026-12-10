using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class UpstreamSourceUpdateService
{

    private static async Task DownloadSnapshotAsyncPhase(string repo, string commit, string dir, CancellationToken token, string zip, string staging, string next)
    {
        try
        {
            RecoverInterruptedSnapshotSwap(dir);
            TryDeleteFile(zip);
            TryDeleteDirectory(staging);
            TryDeleteDirectory(next);

            using var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            downloadCts.CancelAfter(TimeSpan.FromSeconds(90));
            using (var response = await Http.GetAsync(
                $"https://api.github.com/repos/{repo}/zipball/{commit}",
                HttpCompletionOption.ResponseHeadersRead,
                downloadCts.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long contentLength &&
                    contentLength > MaxSnapshotDownloadBytes)
                    throw new InvalidDataException($"GitHub snapshot je příliš velký ({contentLength / 1024 / 1024} MB).");

                await using var input = await response.Content.ReadAsStreamAsync(downloadCts.Token).ConfigureAwait(false);
                await using var output = File.Create(zip);
                var buffer = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    int read = await input.ReadAsync(buffer, downloadCts.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > MaxSnapshotDownloadBytes)
                        throw new InvalidDataException("GitHub snapshot překročil maximální povolenou velikost.");
                    await output.WriteAsync(buffer.AsMemory(0, read), downloadCts.Token).ConfigureAwait(false);
                }
            }

            ValidateSnapshotZip(zip);
            Directory.CreateDirectory(staging);
            await ZipFile.ExtractToDirectoryAsync(zip, staging, overwriteFiles: true, token).ConfigureAwait(false);
            string[] roots = Directory.GetDirectories(staging);
            string extracted = roots.Length == 1 && !Directory.EnumerateFiles(staging).Any()
                ? roots[0]
                : staging;

            if (string.Equals(extracted, staging, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(staging, next);
            }
            else
            {
                Directory.Move(extracted, next);
                TryDeleteDirectory(staging);
            }

            if (!Directory.EnumerateFileSystemEntries(next).Any())
                throw new InvalidDataException("Stažený GitHub snapshot je prázdný.");

            token.ThrowIfCancellationRequested();
            AtomicWriteAllText(Path.Combine(next, ".spanky-source-commit"), commit);
            CommitSnapshotSwap(dir);
        }
        finally
        {
            TryDeleteFile(zip);
            TryDeleteDirectory(staging);
            TryDeleteDirectory(next);
        }
    }
}
