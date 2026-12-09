using System.Reflection;
using System.Runtime.Loader;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private static bool? _winGetClientAvailable;

    private static DateTime _winGetClientAvailableAtUtc;

    private static readonly TimeSpan WinGetClientAvailabilityTtl = TimeSpan.FromMinutes(10);
    public static async Task<string> TestWinGetClientAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        const string script = """
$ErrorActionPreference='Stop'
Import-Module Microsoft.WinGet.Client -ErrorAction Stop
$u=@(Get-WinGetPackage | Where-Object IsUpdateAvailable)
"Microsoft.WinGet.Client OK | updates=$($u.Count)"
""";
        string? inProcess = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromMinutes(3), "Test WinGet klienta překročil časový limit.", token).ConfigureAwait(false);
        if (inProcess is not null) return inProcess;
        return await RunPwshTextAsync(script, TimeSpan.FromMinutes(3), token).ConfigureAwait(false);
    }

    private static readonly object PowerShellAssemblyResolverGate = new();

    private static string? _powerShellAssemblyResolverRoot;

    private static void EnsurePowerShellAssemblyResolver(string parserRoot)
    {
        lock (PowerShellAssemblyResolverGate)
        {
            if (_powerShellAssemblyResolverRoot is null)
            {
                AssemblyLoadContext.Default.Resolving += (context, name) =>
                {
                    string? root = _powerShellAssemblyResolverRoot;
                    if (root is null) return null;
                    string candidate = Path.Combine(root, name.Name + ".dll");
                    return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
                };
            }
            _powerShellAssemblyResolverRoot = parserRoot;
        }
    }

    internal static async Task<string?> TryRunScriptInProcessAsync(
        string script, TimeSpan timeout, string timeoutMessage, CancellationToken token,
        bool allowErrors = false)
    {
        token.ThrowIfCancellationRequested();
        return await Task.Run(
            () => TryRunScriptInProcess(script, timeout, timeoutMessage, token, allowErrors), token).ConfigureAwait(false);
    }

    private static string? TryRunScriptInProcess(
        string script, TimeSpan timeout, string timeoutMessage, CancellationToken token,
        bool allowErrors = false)
    {
        token.ThrowIfCancellationRequested();
        string? parserPath = PowerShellSyntaxService.ResolveParserAssembly();
        if (parserPath is null) return null;

        Assembly? automation = null;
        object? runspace = null;
        object? ps = null;
        using var timeoutSource = new CancellationTokenSource(timeout);
        try
        {
            string parserRoot = Path.GetDirectoryName(parserPath)!;
            EnsurePowerShellAssemblyResolver(parserRoot);
            automation = Assembly.LoadFrom(parserPath);
            Type stateType = automation.GetType("System.Management.Automation.Runspaces.InitialSessionState", true)!;
            object state = InvokePowerShellMethod(stateType, "CreateDefault2")!;
            string userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "PowerShell", "Modules");
            string[] modulePaths = new[] { Path.Combine(parserRoot, "Modules") }
                .Concat(GetConfiguredPowerShellModulePaths())
                .Concat([userRoot])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            object environment = GetPowerShellProperty(state, "EnvironmentVariables")
                ?? throw new MissingMemberException("InitialSessionState.EnvironmentVariables");
            Type entryType = automation.GetType("System.Management.Automation.Runspaces.SessionStateVariableEntry", true)!;
            object entry = Activator.CreateInstance(entryType, "PSModulePath",
                string.Join(Path.PathSeparator, modulePaths), "PowerShell module discovery")!;
            InvokePowerShellMethod(environment, "Add", entry);

            Type runspaceFactory = automation.GetType("System.Management.Automation.Runspaces.RunspaceFactory", true)!;
            runspace = InvokePowerShellMethod(runspaceFactory, "CreateRunspace", state)!;
            InvokePowerShellMethod(runspace, "Open");
            Type powershellType = automation.GetType("System.Management.Automation.PowerShell", true)!;
            ps = InvokePowerShellMethod(powershellType, "Create")!;
            powershellType.GetProperty("Runspace")!.SetValue(ps, runspace);
            MethodInfo stop = powershellType.GetMethod("Stop", Type.EmptyTypes)
                ?? throw new MissingMethodException("System.Management.Automation.PowerShell.Stop");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeoutSource.Token);
            using var registration = linked.Token.Register(() =>
            {
                try { stop.Invoke(ps, null); }
                catch (Exception) { }
            });

            InvokePowerShellMethod(ps, "AddScript", script);
            var results = (System.Collections.IEnumerable)InvokePowerShellMethod(ps, "Invoke")!;
            if (timeoutSource.IsCancellationRequested)
                throw new TimeoutException(timeoutMessage);
            token.ThrowIfCancellationRequested();
            if ((bool)GetPowerShellProperty(ps, "HadErrors")! && !allowErrors)
                return null;

            var output = new List<string>();
            foreach (object result in results)
            {
                object? value = GetPowerShellProperty(result, "BaseObject") ?? result;
                output.Add(value?.ToString() ?? string.Empty);
            }
            return CleanPowerShellMessage(string.Join(Environment.NewLine, output));
        }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException) { throw; }
        catch (Exception ex) when (timeoutSource.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage, ex);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try { (ps as IDisposable)?.Dispose(); }
            finally { (runspace as IDisposable)?.Dispose(); }
        }
    }

    public static async Task<bool> IsWinGetClientAvailableAsync(CancellationToken token = default)
    {
        if (_winGetClientAvailable.HasValue &&
            DateTime.UtcNow - _winGetClientAvailableAtUtc < WinGetClientAvailabilityTtl)
            return _winGetClientAvailable.Value;

        await WinGetClientStatusGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_winGetClientAvailable.HasValue &&
                DateTime.UtcNow - _winGetClientAvailableAtUtc < WinGetClientAvailabilityTtl)
                return _winGetClientAvailable.Value;

            bool available;
            string[]? paths = GetPowerShell7ModulePaths();
            string[]? versions = paths == null
                ? null
                : await Task.Run(
                    () => TryReadModuleVersionsAsync(["Microsoft.WinGet.Client"], paths, token),
                    token).ConfigureAwait(false);
            if (versions != null)
            {
                available = RustNativeCore.TryClassifyWinGetAvailability(versions[0], isNativeVersion: true, out bool nativeAvailable)
                    ? nativeAvailable
                    : versions[0] != "Missing";
            }
            else
            {
                const string script = """
$ErrorActionPreference='SilentlyContinue'
$m=Get-Module -ListAvailable Microsoft.WinGet.Client | Sort-Object Version -Descending | Select-Object -First 1
if($m){ '1' } else { '0' }
""";
                string? text = await TryRunScriptInProcessAsync(
                    script, TimeSpan.FromSeconds(15), "Kontrola WinGet klienta překročila časový limit.", token).ConfigureAwait(false);
                // If native/managed discovery and the in-process query are both
                // unavailable, fail closed instead of starting another pwsh process.
                available = RustNativeCore.TryClassifyWinGetAvailability(text, isNativeVersion: false, out bool nativeAvailable)
                    ? nativeAvailable
                    : text?.Trim() == "1";
            }
            _winGetClientAvailable = available;
            _winGetClientAvailableAtUtc = DateTime.UtcNow;
            return _winGetClientAvailable.Value;
        }
        finally
        {
            WinGetClientStatusGate.Release();
        }
    }

    public static void InvalidateWinGetClientAvailabilityCache()
    {
        _winGetClientAvailable = null;
        _winGetClientAvailableAtUtc = default;
    }
}
