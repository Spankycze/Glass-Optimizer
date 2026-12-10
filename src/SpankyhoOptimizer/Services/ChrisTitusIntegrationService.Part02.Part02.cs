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
        return await StageImmutableRepoAsyncPhase(owner, repo, sha, requiredRelativePath, destination, token, work, zip, extracted, previous);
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