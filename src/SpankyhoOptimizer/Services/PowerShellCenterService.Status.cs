using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    public static async Task<PowerShellCenterStatus> GetStatusAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var cached = GetCachedStatus();
        if (cached != null) return cached;
        await StatusRefreshGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            cached = GetCachedStatus();
            if (cached != null) return cached;
            int generation;
            lock (StatusCacheGate) generation = _cacheGeneration;
            var status = await LoadStatusFreshAsync(token).ConfigureAwait(false);
            lock (StatusCacheGate)
            {
                if (generation == _cacheGeneration)
                {
                    _statusCache = status;
                    _statusCacheAtUtc = DateTime.UtcNow;
                }
            }
            return status;
        }
        finally { StatusRefreshGate.Release(); }
    }

    private static async Task<PowerShellCenterStatus?> TryGetNativeStatusAsync(CancellationToken token)
    {
        // Native discovery covers the installed PS7 module roots; arbitrary
        // script commands still use pwsh.
        string? installRoot = ResolvePowerShell7Root();
        if (installRoot is null) return null;
        string exe = Path.Combine(installRoot, "pwsh.exe");
        string[]? paths = GetPowerShell7ModulePaths();
        if (paths == null || paths.Length == 0) return null;
        string[] names = ["PSReadLine", "Microsoft.PowerShell.PSResourceGet", "PSScriptAnalyzer",
            "Microsoft.WinGet.Client", "Terminal-Icons"];
        string[]? versions = await TryReadModuleVersionsAsync(names, paths, token).ConfigureAwait(false);
        if (versions == null) return null;
        // Oh My Posh version may differ from file product version or PATH shim.
        // A failed version command is Missing in the external script too, so it
        // must not trigger a second pwsh launch just to repeat the same probe.
        string[] pathDirectories = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string? omp = pathDirectories.Concat(GetConfiguredPowerShellModulePaths()).Select(Environment.ExpandEnvironmentVariables)
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(x => Path.Combine(x, "oh-my-posh.exe"))
            .FirstOrDefault(File.Exists);
        string ompVersion = "Missing";
        if (omp != null)
        {
            var result = await ProcessRunner.RunAsync(omp, "version", TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
            if (result.Success)
                ompVersion = result.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "Missing";
        }
        // The native read takes the product version out of the resource in one
        // call; anything it cannot answer for falls back to the managed reader.
        string versionString = RustNativeCore.TryGetVersionInfo(exe, out var nativeVersion)
            ? nativeVersion.ProductVersion ?? ""
            : FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
        if (string.IsNullOrWhiteSpace(versionString)) return null;
        return new PowerShellCenterStatus(versionString, versions[0], versions[1], versions[2],
            versions[3], versions[4], ompVersion);
    }

    private static async Task<string[]?> TryReadModuleVersionsAsync(
        string[] names, string[] paths, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var native = RustNativeCore.TryReadPowerShellModuleVersions(names, paths, token);
        if (native != null)
        {
            var nativeVersions = new string[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (!native.TryGetValue(names[i], out string? version)) return null;
                nativeVersions[i] = version;
            }
            return nativeVersions;
        }

        var versions = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            (bool resolved, string version) = await TryReadModuleVersionAsync(names[i], paths, token).ConfigureAwait(false);
            if (!resolved) return null;
            versions[i] = version;
        }
        return versions;
    }

    private static async Task<(bool Resolved, string Version)> TryReadModuleVersionAsync(
        string name, string[] paths, CancellationToken token)
    {
        Version? best = null;
        foreach (string root in paths)
        {
            token.ThrowIfCancellationRequested();
            string directory = Path.Combine(root, name);
            if (!Directory.Exists(directory)) continue;
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                if (Version.TryParse(Path.GetFileName(child), out var version) &&
                    File.Exists(Path.Combine(child, name + ".psd1")) &&
                    (best == null || version > best))
                    best = version;
            }
            // An unversioned module may contain an arbitrary version, so use
            // the existing PowerShell discovery fallback rather than guess.
            string manifest = Path.Combine(directory, name + ".psd1");
            if (File.Exists(manifest))
            {
                string data = await File.ReadAllTextAsync(manifest, token).ConfigureAwait(false);
                var match = ModuleVersionSingleQuoteRegex().Match(data);
                if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var declaredVersion))
                    return (false, string.Empty);
                if (best == null || declaredVersion > best) best = declaredVersion;
            }
        }
        return (true, best?.ToString() ?? "Missing");
    }

    private static async Task<PowerShellCenterStatus> LoadStatusFreshAsync(CancellationToken token)
    {
        return await LoadStatusFreshAsyncPhase(token);
    }
}
