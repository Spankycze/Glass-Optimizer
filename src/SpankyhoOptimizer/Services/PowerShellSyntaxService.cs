using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Parse PS7 source without evaluating it. In-process parsing is preferred; when the
// installed PowerShell 7 parser cannot be loaded (for example a newer runtime), the
// syntax check runs through a read-only pwsh parse instead.
internal static class PowerShellSyntaxService
{
    private const string ParserAssemblyName = "System.Management.Automation.dll";
    private const string ParseScript =
        "$errors = $null; $null = [System.Management.Automation.Language.Parser]::ParseFile(" +
        "$env:SPANKY_PS_PARSE_TARGET, [ref]$null, [ref]$errors); " +
        "if ($errors -and $errors.Count) { $errors[0].Message } else { 'SPANKY_PARSE_OK' }";

    private static string? _resolvedAssemblyPath;

    internal static async Task ValidateFileAsync(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 4 * 1024 * 1024)
                {
                    string sourceText = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                    byte[] rawUtf8 = System.Text.Encoding.UTF8.GetBytes(sourceText);
                    if (RustNativeCore.TryValidatePowerShellSyntax(
                        rawUtf8, out int syntaxStatus, out _, out _, out string? nativeError) &&
                        syntaxStatus is >= 1 and <= 6 &&
                        !string.IsNullOrWhiteSpace(nativeError))
                    {
                        throw new InvalidOperationException("PowerShell script syntax invalid: " + nativeError);
                    }
                }
            }
            catch (IOException)
            {
                // Let the authoritative parser/pwsh path report any IO failure consistently.
            }
        }

        string? assemblyPath = ResolveParserAssembly();
        if (assemblyPath is not null && TryParseInProcess(assemblyPath, path, out string? syntaxError))
        {
            if (syntaxError is null)
                return;
            throw new InvalidOperationException("PowerShell script syntax invalid: " + syntaxError);
        }

        await ValidateWithPwshAsync(path).ConfigureAwait(false);
    }

    internal static bool TryParseInProcess(
        string assemblyPath, string path, out string? syntaxError,
        string fallbackMessage = "PowerShell syntax error.")
    {
        syntaxError = null;
        Assembly assembly;
        MethodInfo? method;
        try
        {
            assembly = Assembly.LoadFrom(assemblyPath);
            Type parser = assembly.GetType("System.Management.Automation.Language.Parser", throwOnError: true)!;
            method = parser.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "ParseFile" && m.GetParameters().Length == 3);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException
                                       or TypeLoadException or MissingMethodException or TypeInitializationException)
        {
            return false;
        }

        if (method is null)
            return false;

        object?[] arguments = { path, null, null };
        try
        {
            method.Invoke(null, arguments);
        }
        catch (Exception ex) when (ex is TargetInvocationException or InvalidOperationException
                                       or NotSupportedException or TypeInitializationException)
        {
            // The hosted parser can fail on its own infrastructure (missing satellite
            // resources, ETW provider). Out-of-process pwsh still validates strictly.
            return false;
        }

        if (arguments[2] is Array errors && errors.Length > 0)
        {
            object? first = errors.GetValue(0);
            syntaxError = first?.GetType().GetProperty("Message")?.GetValue(first)?.ToString()
                ?? fallbackMessage;
        }

        return true;
    }

    private static async Task ValidateWithPwshAsync(string path)
    {
        string pwsh = FindOnPath("pwsh.exe")
            ?? throw new InvalidOperationException("PowerShell 7 parser assembly is unavailable.");
        string arguments = "-NoLogo -NoProfile -NonInteractive -Command \"" + ParseScript + "\"";
        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPANKY_PS_PARSE_TARGET"] = Path.GetFullPath(path),
        };

        ProcessResult result = await ProcessRunner.RunAsync(
            pwsh, arguments, TimeSpan.FromSeconds(30), CancellationToken.None,
            logNonZeroExitAsError: false, caller: nameof(PowerShellSyntaxService),
            environmentVariables: environment).ConfigureAwait(false);

        if (RustNativeCore.TryClassifyPwshParseOutput(
            result.Success, result.StdOut, result.StdErr, out int parseStatus, out string? parseError))
        {
            if (parseStatus == RustNativeCore.PsPwshParseOk)
                return;
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(parseError) ? "PowerShell 7 parser failed." : parseError);
        }

        if (!result.Success)
            throw new InvalidOperationException("PowerShell 7 parser failed: " + result.StdErr.Trim());
        if (!string.Equals(result.StdOut.Trim(), "SPANKY_PARSE_OK", StringComparison.Ordinal))
            throw new InvalidOperationException("PowerShell script syntax invalid: " + result.StdOut.Trim());
    }

    // PowerShell 7 ships as an MSI (Program Files\PowerShell\7) or as a portable
    // extract; a Store/MSIX package under WindowsApps cannot be loaded in place and a
    // lone copied assembly loses the resources the hosted parser initializes.
    internal static string? ResolveParserAssembly()
    {
        if (_resolvedAssemblyPath is not null && File.Exists(_resolvedAssemblyPath))
            return _resolvedAssemblyPath;

        foreach (string candidate in EnumerateCandidates())
        {
            if (!File.Exists(candidate))
                continue;

            _resolvedAssemblyPath = candidate;
            return candidate;
        }

        return null;
    }

    private static IEnumerable<string> EnumerateCandidates()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Path.Combine(programFiles, "PowerShell", "7", ParserAssemblyName);

        // A pwsh.exe on PATH sits next to the parser assembly in MSI and portable installs.
        string? onPath = FindOnPath("pwsh.exe");
        if (onPath is not null)
            yield return Path.Combine(Path.GetDirectoryName(onPath)!, ParserAssemblyName);
    }

    private static string? FindOnPath(string fileName)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (RustNativeCore.TryExtractPathCandidates(path, fileName, out List<string> nativeCandidates))
        {
            foreach (string candidate in nativeCandidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = directory.Trim().Trim('"');
            if (trimmed.Length == 0)
                continue;
            string candidate;
            try
            {
                candidate = Path.Combine(trimmed, fileName);
            }
            catch (ArgumentException)
            {
                continue;
            }
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
