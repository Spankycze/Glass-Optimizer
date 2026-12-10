using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Linq;
using System.Net.Http;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class ChrisTitusIntegrationService
{
    private static async Task<StagedRepository> StageImmutableRepoAsync(
        string owner,
        string repo,
        string sha,
        string requiredRelativePath,
        string destination,
        CancellationToken token)
    {
        if (!IsGitHubCommit(sha))
            throw new InvalidDataException("Refusing to stage a non-immutable GitHub ref.");
        Directory.CreateDirectory(Root);
        string work = Path.Combine(Root, ".stage-" + repo + "-" + Guid.NewGuid().ToString("N"));
        string zip = work + ".zip";
        string extracted = work + "-extract";
        string? previous = null;
        try
        {
            Directory.CreateDirectory(work);
            Directory.Delete(work, true);

            string url = $"https://codeload.github.com/{owner}/{repo}/zip/{sha}";
            using HttpResponseMessage response = await Client.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            const long maxCompressed = 32L * 1024 * 1024;
            if (response.Content.Headers.ContentLength > maxCompressed)
                throw new InvalidDataException("GitHub integration archive exceeds 32 MiB compressed limit.");
            await using (Stream input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var output = new FileStream(
                zip, FileMode.Create, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous))
            {
                byte[] buffer = new byte[131072];
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + read > maxCompressed)
                        throw new InvalidDataException("GitHub integration archive exceeds 32 MiB compressed limit.");
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                }
            }
            // Validate archive accounting before extraction to avoid zip bombs.
            using (var archive = ZipFile.OpenRead(zip))
            {
                if (archive.Entries.Count > 5000 ||
                    archive.Entries.Sum(x => x.Length) > 128L * 1024 * 1024)
                    throw new InvalidDataException("GitHub integration archive exceeds safe extraction limits.");
            }
            Directory.CreateDirectory(extracted);
            await ZipFile.ExtractToDirectoryAsync(zip, extracted, overwriteFiles: true, token)
                .ConfigureAwait(false);
            // The archive layout is not ours to assume: a package without a
            // top-level directory, or one that carries two, escaped Single() as a
            // bare "Sequence contains no elements" / "...more than one element"
            // that named neither the archive nor the reason. Every other
            // archive-shape failure in this method is a typed InvalidDataException
            // identifying owner/repo@sha, so resolve the root the same way and
            // accept a nested root only when it unambiguously carries the file.
            string[] roots = Directory.EnumerateDirectories(extracted).ToArray();
            if (roots.Length == 0)
                throw new InvalidDataException(
                    $"Archiv {owner}/{repo}@{ShortSha(sha)} neobsahuje žádný kořenový adresář.");
            string source = roots.Length == 1
                ? roots[0]
                : roots.Where(root => File.Exists(Path.Combine(root, requiredRelativePath))).ToArray()
                    is { Length: 1 } unique
                    ? unique[0]
                    : throw new InvalidDataException(
                        $"Archiv {owner}/{repo}@{ShortSha(sha)} má {roots.Length} kořenových adresářů a žádný " +
                        $"jednoznačně neobsahuje {requiredRelativePath}.");
            string required = Path.Combine(source, requiredRelativePath);
            if (!File.Exists(required))
                throw new InvalidDataException($"Archiv {owner}/{repo}@{ShortSha(sha)} neobsahuje {requiredRelativePath}.");

            if (Directory.Exists(destination))
            {
                previous = destination + ".previous-" + Guid.NewGuid().ToString("N");
                Directory.Move(destination, previous);
            }

            Directory.Move(source, destination);
            return new StagedRepository(destination, previous);
        }
        catch
        {
            if (previous != null && Directory.Exists(previous))
            {
                // Preserve the previous version even if the target rename failed.
                if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
                Directory.Move(previous, destination);
            }
            throw;
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
            try { if (Directory.Exists(extracted)) Directory.Delete(extracted, true); } catch { }
            try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
        }
    }

    private static async Task<ProcessResult> RunPowerShellFileAsync(
        string script,
        string arguments,
        TimeSpan timeout,
        CancellationToken token)
    {
        string args = $"-NoLogo -NoProfile -ExecutionPolicy Bypass -File \"{script}\"";
        if (!string.IsNullOrWhiteSpace(arguments))
            args += " " + arguments.Trim();
        return await ProcessRunner.RunAsync(PwshPath, args, timeout, token).ConfigureAwait(false);
    }

    private static void EnsureSuccess(ProcessResult result, string operation)
    {
        if (result.Success) return;
        string detail = (result.StdErr + Environment.NewLine + result.StdOut).Trim();
        if (detail.Length > 1800) detail = detail[^1800..];
        throw new InvalidOperationException(
            string.IsNullOrWhiteSpace(detail)
                ? $"{operation} selhal s kódem {result.ExitCode}."
                : $"{operation} selhal: {detail}");
    }

    private static void EnsureAdministrator(string operation)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException($"{operation} vyžaduje spuštění Spankyho Optimizeru jako správce.");
    }

    private static void WriteInstalledCommit(string repoRoot, string sha)
    {
        Directory.CreateDirectory(repoRoot);
        File.WriteAllText(Path.Combine(repoRoot, ".spanky-source-sha"), sha.Trim());
    }

    private static string ReadInstalledCommit(string repoRoot)
    {
        try
        {
            string path = Path.Combine(repoRoot, ".spanky-source-sha");
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ShortSha(string sha) =>
        string.IsNullOrWhiteSpace(sha)
            ? "unknown"
            : sha[..Math.Min(8, sha.Length)];
}
