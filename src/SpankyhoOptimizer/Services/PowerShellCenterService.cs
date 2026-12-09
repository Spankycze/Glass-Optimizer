using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record PowerShellCenterStatus(
    string PowerShellVersion,
    string PSReadLineVersion,
    string PSResourceGetVersion,
    string PSScriptAnalyzerVersion,
    string WinGetClientVersion,
    string TerminalIconsVersion,
    string OhMyPoshVersion);

public sealed record PowerShellModuleStatus(string Name, string Version, bool Installed);

public sealed record PsReadLineProfileOptions(
    string EditMode,
    string PredictionSource,
    string PredictionViewStyle,
    int MaximumHistoryCount,
    bool HistoryNoDuplicates,
    bool HistorySearchCursorMovesToEnd,
    bool BellOff,
    bool HistoryArrowSearch,
    bool MenuCompleteTab);

public static partial class PowerShellCenterService
{

    [GeneratedRegex("_x[0-9A-Fa-f]{4}_", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ClixmlHexEscapeRegex();

    [GeneratedRegex("\u001B\\[[0-9;]*[A-Za-z]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"^\s*ModuleVersion\s*=\s*'(?<version>\d+(?:\.\d+){1,3})'", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ModuleVersionSingleQuoteRegex();

    [GeneratedRegex(@"^\s*ModuleVersion\s*=\s*['""](?<version>\d+(?:\.\d+){1,3})['""]", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ModuleVersionQuotedRegex();

    [GeneratedRegex(@"@'\r?\n.*?^\s*'@", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex SingleQuotedHereStringRegex();

    [GeneratedRegex(@"@""\r?\n.*?^\s*""@", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex DoubleQuotedHereStringRegex();

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BlockCommentRegex();

    [GeneratedRegex(@"^\s*(?:CmdletsToExport|FunctionsToExport)\s*=\s*(?<value>@\([^)]*\)|'[^']*'|""[^""]*"")", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ModuleExportsFieldRegex();

    [GeneratedRegex(@"(?:^|[\s,(])['""]\*['""](?:$|[\s,)])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex WildcardExportRegex();

    private static readonly SemaphoreSlim WinGetClientStatusGate = new(1, 1);

    private static readonly SemaphoreSlim StatusRefreshGate = new(1, 1);

    private static readonly object StatusCacheGate = new();

    private static readonly TimeSpan StatusCacheTtl = TimeSpan.FromSeconds(45);

    private static PowerShellCenterStatus? _statusCache;

    private static DateTime _statusCacheAtUtc;

    private static int _statusProcessLoads;

    private static int _statusInProcessLoads;

    private static int _statusNativeLoads;

    internal static int StatusNativeLoadsForDiagnostics => Volatile.Read(ref _statusNativeLoads);

    internal static int StatusInProcessLoadsForDiagnostics => Volatile.Read(ref _statusInProcessLoads);

    private static readonly SemaphoreSlim ModulesRefreshGate = new(1, 1);

    private static IReadOnlyList<PowerShellModuleStatus>? _modulesCache;

    private static DateTime _modulesCacheAtUtc;

    private static int _cacheGeneration;

    private static int _modulesProcessLoads;

    private static int _modulesInProcessLoads;

    private static int _modulesNativeLoads;

    internal static int ModulesProcessLoadsForDiagnostics => Volatile.Read(ref _modulesProcessLoads);

    internal static int ModulesInProcessLoadsForDiagnostics => Volatile.Read(ref _modulesInProcessLoads);

    internal static int ModulesNativeLoadsForDiagnostics => Volatile.Read(ref _modulesNativeLoads);

    internal static int StatusProcessLoadsForDiagnostics => Volatile.Read(ref _statusProcessLoads);

    internal static void InvalidateStatusCache()
    {
        lock (StatusCacheGate)
        {
            _statusCache = null;
            _statusCacheAtUtc = default;
            _modulesCache = null;
            _modulesCacheAtUtc = default;
            _cacheGeneration++;
        }
    }

    private static IReadOnlyList<PowerShellModuleStatus>? GetCachedModules()
    {
        lock (StatusCacheGate)
            return _modulesCache != null && DateTime.UtcNow - _modulesCacheAtUtc < StatusCacheTtl
                ? _modulesCache : null;
    }

    private static PowerShellCenterStatus? GetCachedStatus()
    {
        lock (StatusCacheGate)
            return _statusCache != null && DateTime.UtcNow - _statusCacheAtUtc < StatusCacheTtl
                ? _statusCache : null;
    }

    private static string PwshPath =>
        ResolvePowerShell7Root() is string root ? Path.Combine(root, "pwsh.exe") : "pwsh.exe";

    private static string? ResolvePowerShell7Root()
    {
        string installedRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerShell", "7");
        if (File.Exists(Path.Combine(installedRoot, "pwsh.exe"))) return installedRoot;
        string? parser = PowerShellSyntaxService.ResolveParserAssembly();
        if (parser is null) return null;
        string parserRoot = Path.GetDirectoryName(parser)!;
        return File.Exists(Path.Combine(parserRoot, "pwsh.exe")) ? parserRoot : null;
    }

    private static string[] GetConfiguredPowerShellModulePaths()
    {
        string? rawPaths = Environment.GetEnvironmentVariable("PSModulePath");
        string[] configuredPaths = string.IsNullOrWhiteSpace(rawPaths)
            ? []
            : rawPaths.Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return configuredPaths
            .Select(path => Environment.ExpandEnvironmentVariables(path).Trim().Trim('"'))
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string[]? GetPowerShell7ModulePaths()
    {
        string? installRoot = ResolvePowerShell7Root();
        if (installRoot is null) return null;

        string userRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PowerShell", "Modules");
        return GetConfiguredPowerShellModulePaths()
            .Concat([Path.Combine(installRoot, "Modules"), userRoot])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string PowerShell7ProfilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "PowerShell", "Microsoft.PowerShell_profile.ps1");

    private static string EncodeCommand(string script) =>
        Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    private static async Task<ProcessResult> RunPwshAsync(string script, TimeSpan timeout, CancellationToken token)
    {
        await FaultInjectionService.InjectAsync("powershell.run", token).ConfigureAwait(false);
        return await ProcessRunner.RunAsync(
            PwshPath,
            $"-NoLogo -NoProfile -NonInteractive -EncodedCommand {EncodeCommand(script)}",
            timeout,
            token).ConfigureAwait(false);
    }

    private static async Task<string> RunPwshTextAsync(string script, TimeSpan timeout, CancellationToken token)
    {
        var result = await RunPwshAsync(script, timeout, token).ConfigureAwait(false);
        if (!result.Success)
        {
            string clean = CleanPowerShellMessage(result.StdErr);
            if (string.IsNullOrWhiteSpace(clean))
                clean = CleanPowerShellMessage(result.StdOut);
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(clean)
                    ? $"PowerShell skončil kódem {result.ExitCode}."
                    : clean);
        }
        return CleanPowerShellMessage(result.StdOut);
    }
}
