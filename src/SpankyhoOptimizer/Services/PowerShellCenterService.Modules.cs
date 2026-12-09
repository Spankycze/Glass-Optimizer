using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    public static async Task<IReadOnlyList<PowerShellModuleStatus>> GetManagedModulesAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var cached = GetCachedModules();
        if (cached != null) return cached;
        await ModulesRefreshGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            cached = GetCachedModules();
            if (cached != null) return cached;
            int generation;
            lock (StatusCacheGate) generation = _cacheGeneration;
            var modules = await LoadManagedModulesFreshAsync(token).ConfigureAwait(false);
            lock (StatusCacheGate)
            {
                if (generation == _cacheGeneration)
                {
                    _modulesCache = modules;
                    _modulesCacheAtUtc = DateTime.UtcNow;
                }
            }
            return modules;
        }
        finally { ModulesRefreshGate.Release(); }
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>> LoadManagedModulesFreshAsync(CancellationToken token)
    {
        var native = await Task.Run(() => TryGetNativeManagedModulesAsync(token), token).ConfigureAwait(false);
        if (native != null)
        {
            Interlocked.Increment(ref _modulesNativeLoads);
            return native;
        }
        return await LoadManagedModulesWithPwshAsync(token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>?> TryGetNativeManagedModulesAsync(CancellationToken token)
    {
        string[]? paths = GetPowerShell7ModulePaths();
        if (paths == null || paths.Length == 0) return null;

        string[] names = ["PSReadLine", "Microsoft.PowerShell.PSResourceGet", "PSScriptAnalyzer",
            "Microsoft.WinGet.Client", "Terminal-Icons", "PSFzf", "posh-git"];
        string[]? versions = await TryReadModuleVersionsAsync(names, paths, token).ConfigureAwait(false);
        if (versions == null) return null;
        var list = new List<PowerShellModuleStatus>(names.Length);
        for (int i = 0; i < names.Length; i++)
        {
            bool installed = versions[i] != "Missing";
            list.Add(new PowerShellModuleStatus(names[i], installed ? versions[i] : string.Empty, installed));
        }
        return list;
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>> LoadManagedModulesWithPwshAsync(CancellationToken token)
    {
        const string script = """
$ErrorActionPreference='SilentlyContinue'
$names=@('PSReadLine','Microsoft.PowerShell.PSResourceGet','PSScriptAnalyzer','Microsoft.WinGet.Client','Terminal-Icons','PSFzf','posh-git')
foreach($name in $names){
  $m=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
  if($m){ "$name|$($m.Version)" } else { "$name|" }
}
""";
        string? text = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromSeconds(20), "Inventář PowerShell modulů překročil časový limit.", token).ConfigureAwait(false);
        if (text is null)
        {
            Interlocked.Increment(ref _modulesProcessLoads);
            text = await RunPwshTextAsync(script, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        }
        else
        {
            Interlocked.Increment(ref _modulesInProcessLoads);
        }
        if (RustNativeCore.TryParsePowerShellModuleInventory(text, out var nativeModules) && nativeModules is not null)
            return nativeModules;
        var list = new List<PowerShellModuleStatus>();
        foreach (string line in text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = line.Split('|', 2);
            if (p.Length == 0) continue;
            string ver = p.Length > 1 ? p[1].Trim() : string.Empty;
            list.Add(new PowerShellModuleStatus(p[0].Trim(), ver, ver.Length > 0));
        }
        return list;
    }

    private static string? ReadDeclaredModuleVersion(string manifestPath)
    {
        try
        {
            string data = File.ReadAllText(manifestPath);
            if (RustNativeCore.TryParseDeclaredPowerShellModuleVersion(data, out string? nativeVersion))
                return nativeVersion;
            var match = ModuleVersionQuotedRegex().Match(data);
            return match.Success ? match.Groups["version"].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static object? InvokePowerShellMethod(object target, string name, params object?[] arguments)
    {
        Type type = target as Type ?? target.GetType();
        MethodInfo method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Single(m => m.Name == name && !m.IsGenericMethodDefinition && m.GetParameters().Length == arguments.Length &&
                         m.GetParameters().Zip(arguments).All(p => p.Second is null || p.First.ParameterType.IsInstanceOfType(p.Second)));
        try
        {
            return method.Invoke(target is Type ? null : target, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static object? GetPowerShellProperty(object target, string name) =>
        target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);
}
