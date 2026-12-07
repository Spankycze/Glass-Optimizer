using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{
    public static async Task<string> InstallResourceAsync(string name, CancellationToken token = default)
    {
        string safe;
        bool isWinGetClient;
        if (RustNativeCore.TrySanitizePowerShellModuleName(name, out string nativeSafe, out bool nativeWinGet))
        {
            safe = nativeSafe;
            isWinGetClient = nativeWinGet;
        }
        else
        {
            safe = (name ?? string.Empty).Replace("'", "''").Trim();
            isWinGetClient = string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase);
        }
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        }
        finally
        {
            // Install-PSResource may have completed before a later read-back
            // line throws or the token cancels; stale version caches must not
            // survive a mutation that already happened.
            if (isWinGetClient)
                InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

    public static async Task<string> UpdateResourceAsync(string name, CancellationToken token = default)
    {
        string safe;
        bool isWinGetClient;
        if (RustNativeCore.TrySanitizePowerShellModuleName(name, out string nativeSafe, out bool nativeWinGet))
        {
            safe = nativeSafe;
            isWinGetClient = nativeWinGet;
        }
        else
        {
            safe = (name ?? string.Empty).Replace("'", "''").Trim();
            isWinGetClient = string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase);
        }
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "$installed=$null\n" +
            "try { $installed=Get-InstalledPSResource -Name '" + safe + "' -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}\n" +
            "if($installed){\n" +
            "  Update-PSResource -Name '" + safe + "' -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet\n" +
            "} else {\n" +
            "  Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "}\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci/aktualizaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        }
        finally
        {
            if (isWinGetClient)
                InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

    public static async Task<string> UpdateManagedResourcesAsync(CancellationToken token = default)
    {
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        const string script = """
$ErrorActionPreference='Stop'
Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop
$names=@('PSReadLine','PSScriptAnalyzer','Terminal-Icons','Microsoft.WinGet.Client','PSFzf','posh-git')
$out=@()
$errors=@()
foreach($name in $names){
  $m=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
  if(-not $m){ continue }
  try {
    $installed=$null
    try { $installed=Get-InstalledPSResource -Name $name -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}
    if($installed){
      Update-PSResource -Name $name -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet
    } else {
      Install-PSResource -Name $name -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet
    }
    $n=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
    $out += "$name $($n.Version)"
  } catch {
    $errors += "$name ERROR: $($_.Exception.Message)"
  }
}
if($errors.Count){ throw ('Managed resource update failed: ' + ($errors -join '; ')) }
$out -join [Environment]::NewLine
""";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(12), token).ConfigureAwait(false);
        }
        finally
        {
            // The batch script keeps going after a per-module failure and
            // throws only at the end, yet earlier modules were already
            // updated on disk; cancel mid-run has the same effect.
            InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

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

    public static async Task<string> EnsurePSReadLineAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSReadLine", token).ConfigureAwait(false);

    public static async Task<string> EnsureWinGetClientAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("Microsoft.WinGet.Client", token).ConfigureAwait(false);

    public static async Task<string> EnsurePSScriptAnalyzerAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSScriptAnalyzer", token).ConfigureAwait(false);

    public static async Task<string> EnsureTerminalIconsAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("Terminal-Icons", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module Terminal-Icons -ErrorAction SilentlyContinue"), "Terminal-Icons");
        return result;
    }

    public static async Task<string> EnsurePSFzfAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("PSFzf", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module PSFzf -ErrorAction SilentlyContinue"), "PSFzf");
        return result;
    }

    public static async Task<string> EnsurePoshGitAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("posh-git", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module posh-git -ErrorAction SilentlyContinue"), "posh-git");
        return result;
    }

    public static void EnableZoxideInProfile()
    {
        const string command = "$cache=Join-Path $env:LOCALAPPDATA 'SpankyhoOptimizer\\Cache\\zoxide-init.ps1'; if(Test-Path -LiteralPath $cache){. $cache}else{$z=Get-Command zoxide -ErrorAction SilentlyContinue;if($z){New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cache)|Out-Null;& $z.Source init powershell | Set-Content -LiteralPath $cache -Encoding utf8;. $cache}}";
        EnsureProfileLine(DeferredProfileLine(command), "zoxide");
    }

    private static async Task<string> InstallOrUpdateResourceAsync(string name, CancellationToken token)
    {
        var modules = await GetManagedModulesAsync(token).ConfigureAwait(false);
        bool installed = modules.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.Installed);
        return installed
            ? await UpdateResourceAsync(name, token).ConfigureAwait(false)
            : await InstallResourceAsync(name, token).ConfigureAwait(false);
    }

    public static async Task<string> EnsureOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "install --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        bool isOk = RustNativeCore.TryClassifyWinGetExit(result.Success, result.ExitCode, isInstall: true, out bool nativeOk)
            ? nativeOk
            : result.Success || result.ExitCode == unchecked((int)0x8A15002B);
        if (!isOk)
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh připraven." : result.StdOut.Trim();
    }

    public static async Task<string> UpdateOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "upgrade --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        bool isOk = RustNativeCore.TryClassifyWinGetExit(result.Success, result.ExitCode, isInstall: false, out bool nativeOk)
            ? nativeOk
            : result.Success;
        if (!isOk)
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh aktualizován." : result.StdOut.Trim();
    }

    public static void EnableOhMyPoshInProfile(string themePath = "")
    {
        string command = RustNativeCore.TryBuildOhMyPoshCommand(themePath, out string nativeCommand)
            ? nativeCommand
            : (string.IsNullOrWhiteSpace(themePath)
                ? "oh-my-posh init pwsh | Invoke-Expression"
                : $"oh-my-posh init pwsh --config '{themePath.Replace("'", "''")}' | Invoke-Expression");
        EnsureProfileLine(DeferredProfileLine(command), "OhMyPosh");
    }

    private static string DeferredProfileLine(string command)
    {
        if (RustNativeCore.TryBuildDeferredPowerShellProfileLine(command, out string nativeLine))
            return nativeLine;
        string escaped = command.Replace("'", "''", StringComparison.Ordinal);
        return $"Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {{ Invoke-Expression '{escaped}' }} | Out-Null";
    }

    private static void EnsureProfileLine(string line, string tag)
    {
        string profile = PowerShell7ProfilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
        string existing = File.Exists(profile) ? File.ReadAllText(profile) : string.Empty;
        if (RustNativeCore.TryUpsertPowerShellProfileLine(existing, tag, line, out bool changed, out string nativeUpdated))
        {
            if (changed)
                File.WriteAllText(profile, nativeUpdated, new UTF8Encoding(false));
            return;
        }
        string marker = $"# Spankyho:{tag}";

        int markerIndex = existing.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex >= 0)
        {
            int lineStart = existing.IndexOf('\n', markerIndex);
            if (lineStart < 0)
            {
                File.WriteAllText(profile, existing.TrimEnd() + Environment.NewLine + line + Environment.NewLine,
                    new UTF8Encoding(false));
                return;
            }

            lineStart++;
            int lineEnd = existing.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = existing.Length;
            string current = existing[lineStart..lineEnd].TrimEnd('\r');
            if (string.Equals(current, line, StringComparison.Ordinal)) return;

            string updated = existing[..lineStart] + line +
                (lineEnd < existing.Length ? existing[lineEnd..] : Environment.NewLine);
            File.WriteAllText(profile, updated, new UTF8Encoding(false));
            return;
        }

        string append = $"{Environment.NewLine}{marker}{Environment.NewLine}{line}{Environment.NewLine}";
        File.AppendAllText(profile, append, new UTF8Encoding(false));
    }

    public static int ApplyFastStartupProfile()
    {
        string profile = PowerShell7ProfilePath;
        if (!File.Exists(profile)) return 0;

        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) File.Copy(profile, backup, false);

        string text = File.ReadAllText(profile);
        if (RustNativeCore.TryStripFastStartupPowerShellProfile(text, out int nativeRemoved, out string nativeUpdated))
        {
            if (nativeRemoved > 0)
                File.WriteAllText(profile, nativeUpdated, new UTF8Encoding(false));
            return nativeRemoved;
        }
        int removed = 0;
        foreach (string tag in new[] { "OhMyPosh", "Terminal-Icons", "PSFzf", "posh-git", "zoxide" })
        {
            string marker = "# Spankyho:" + tag;
            int start = text.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) continue;
            int end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            else
            {
                int second = text.IndexOf('\n', end + 1);
                end = second < 0 ? text.Length : second + 1;
            }
            text = text.Remove(start, end - start);
            removed++;
        }

        if (removed > 0)
            File.WriteAllText(profile, text.TrimEnd() + Environment.NewLine, new UTF8Encoding(false));
        return removed;
    }

    public static bool RestoreFastStartupProfileBackup()
    {
        string profile = PowerShell7ProfilePath;
        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) return false;
        File.Copy(backup, profile, true);
        return true;
    }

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

    public static string RunProfileIdempotencySmoke()
    {
        string profile = PowerShell7ProfilePath;
        bool existed = File.Exists(profile);
        string original = existed ? File.ReadAllText(profile) : string.Empty;
        var options = new PsReadLineProfileOptions(
            "Windows", "History", "ListView", 10000,
            true, true, true, true, true);
        try
        {
            ApplyPsReadLineProfile(options);
            string first = File.ReadAllText(profile);
            ApplyPsReadLineProfile(options);
            string second = File.ReadAllText(profile);
            if (!string.Equals(first, second, StringComparison.Ordinal))
                throw new InvalidOperationException("Opakované použití stejného PowerShell profilu změnilo obsah.");
            return "SHELL_SETUP_IDEMPOTENCY_SMOKE_OK bytes=" + Encoding.UTF8.GetByteCount(second);
        }
        finally
        {
            try
            {
                if (existed)
                    File.WriteAllText(profile, original, new UTF8Encoding(false));
                else if (File.Exists(profile))
                    File.Delete(profile);
            }
            catch (Exception ex)
            {
                LogService.Error("shell", "Idempotency smoke profile restore failed", ex);
            }
        }
    }
}
