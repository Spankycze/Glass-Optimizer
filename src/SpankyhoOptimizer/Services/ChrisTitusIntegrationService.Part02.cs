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
    // The upstream installers can alter a user-owned config file. Snapshot it
    // in memory before invoking PowerShell, restore on failure, clear bytes at end.
    private sealed class UserFileSnapshot : IDisposable
    {
        private readonly string _path;
        private readonly byte[]? _before;
        private bool _committed;
        public UserFileSnapshot(string path)
        {
            _path = path;
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                if (info.Length > 8L * 1024 * 1024)
                    throw new InvalidDataException("Refusing to snapshot a configuration file over 8 MiB.");
                _before = File.ReadAllBytes(path);
            }
        }
        public void Commit() => _committed = true;
        public void Dispose()
        {
            try
            {
                if (_committed) return;
                if (_before == null)
                {
                    if (File.Exists(_path)) File.Delete(_path);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                    AtomicFileService.WriteAllBytesAtomic(_path, _before);
                }
                LogService.Info("integrations", "User configuration rollback completed");
            }
            finally
            {
                if (_before != null)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(_before);
            }
        }
    }

    // Owns the previous checkout until its replacement has completed installation
    // and read-back. Dispose rolls back failed/cancelled installers automatically.
    private sealed class StagedRepository(string rootPath, string? previousPath) : IDisposable
    {
        public string RootPath { get; } = rootPath;
        private bool _committed;
        public void Commit()
        {
            _committed = true;
            if (previousPath != null && Directory.Exists(previousPath))
            {
                try { Directory.Delete(previousPath, recursive: true); }
                catch (Exception ex) { LogService.Info("integrations", "Old repo backup retained: " + ex.Message); }
            }
        }

        public void Dispose()
        {
            if (_committed) return;
            try
            {
                if (Directory.Exists(RootPath)) Directory.Delete(RootPath, recursive: true);
                if (previousPath != null && Directory.Exists(previousPath))
                    Directory.Move(previousPath, RootPath);
                LogService.Info("integrations", "Integration repository rollback completed");
            }
            catch (Exception ex)
            {
                // Keep .previous-* on disk for manual recovery if files are locked.
                LogService.Error("integrations", "Integration repository rollback failed; backup retained at " +
                    (previousPath ?? "(none)"), ex);
                throw;
            }
        }
    }

    // Disk-only smoke; never opens the user's PowerShell/Codex configuration.
    internal static void RunStagingTransactionSmoke()
    {
        string temp = Path.Combine(Path.GetTempPath(), "SpankyRepoTx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string root = Path.Combine(temp, "repo");
            string old = root + ".previous-test";
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "original.txt"), "old");
            Directory.Move(root, old);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "replacement.txt"), "new");
            using (new StagedRepository(root, old)) { /* simulate installer failure */ }
            if (!File.Exists(Path.Combine(root, "original.txt")) ||
                File.Exists(Path.Combine(root, "replacement.txt")) || Directory.Exists(old))
                throw new InvalidOperationException("Failed integration staging did not roll back.");
            Directory.Move(root, old);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "replacement.txt"), "new");
            using (var transaction = new StagedRepository(root, old))
                transaction.Commit();
            if (!File.Exists(Path.Combine(root, "replacement.txt")) || Directory.Exists(old))
                throw new InvalidOperationException("Successful integration staging did not commit.");

            // Verify profile/config snapshots on failure, success and new file.
            string config = Path.Combine(temp, "config.toml");
            File.WriteAllText(config, "existing=1");
            using (new UserFileSnapshot(config))
                File.WriteAllText(config, "broken=2");
            if (File.ReadAllText(config) != "existing=1")
                throw new InvalidOperationException("Config rollback failed.");
            using (var snapshot = new UserFileSnapshot(config))
            {
                File.WriteAllText(config, "updated=3");
                snapshot.Commit();
            }
            if (File.ReadAllText(config) != "updated=3")
                throw new InvalidOperationException("Committed config was reverted.");
            string newConfig = Path.Combine(temp, "created.toml");
            using (new UserFileSnapshot(newConfig))
                File.WriteAllText(newConfig, "temporary=1");
            if (File.Exists(newConfig))
                throw new InvalidOperationException("Failed new config was not removed.");

        }
        finally { Directory.Delete(temp, recursive: true); }
    }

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
